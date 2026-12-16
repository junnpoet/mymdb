using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MyMdb.Core.DataSources;
using MyMdb.Core.Models;
using MyMdb.Core.Parsing;
using MyMdb.Core.SyncLogs;

namespace MyMdb.Core.GoogleDrive;

public sealed class GoogleDriveCatalogSource : ICatalogDataSource
{
    private static readonly string[] IndexedAssetFolders = ["Posters", "Backdrops", "Actors", "Covers"];

    private readonly GoogleOAuthClient _oauthClient;
    private readonly GoogleDriveApiClient _driveApi;
    private readonly string _rootFolderId;
    private readonly string _cacheDirectory;
    private readonly ISyncLogSink? _logSink;
    private readonly EmdbParser _parser = new();
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _downloadLocks = new();

    private DriveCacheIndex? _index;

    public GoogleDriveCatalogSource(
        GoogleOAuthClient oauthClient,
        GoogleDriveApiClient driveApi,
        string rootFolderId,
        string cacheDirectory,
        ISyncLogSink? logSink = null)
    {
        ArgumentNullException.ThrowIfNull(oauthClient);
        ArgumentNullException.ThrowIfNull(driveApi);
        ArgumentException.ThrowIfNullOrWhiteSpace(rootFolderId);
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);

        _oauthClient = oauthClient;
        _driveApi = driveApi;
        _rootFolderId = rootFolderId;
        _cacheDirectory = cacheDirectory;
        _logSink = logSink;
    }

    private string CachedDatPath => Path.Combine(_cacheDirectory, "emdb.dat");
    private string IndexPath => Path.Combine(_cacheDirectory, "drive-index.json");

    public bool RequiresAuthentication => !_oauthClient.HasSavedToken;
    public bool SupportsSignOut => true;

    public void SignOut() => _oauthClient.ClearSavedToken();

    public async Task<Catalog> LoadCatalogAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            _index ??= LoadSavedIndex();

            if (!forceRefresh && File.Exists(CachedDatPath))
            {
                return await ParseCachedCatalogAsync(cancellationToken);
            }

            await SyncMetadataAndDatabaseAsync(cancellationToken);
            return await ParseCachedCatalogAsync(cancellationToken);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<MediaEntry> UpdateWatchedStatusAsync(
        int entryId,
        string entryTitle,
        bool watched,
        DateOnly watchedDate,
        CancellationToken cancellationToken = default)
    {
        await _syncLock.WaitAsync(cancellationToken);
        var sw = Stopwatch.StartNew();
        var log = new StringBuilder();
        void Log(string line) => log.AppendLine($"[{DateTimeOffset.Now:HH:mm:ss.fff}] {line}");

        var stateLabel = watched ? "Visto" : "No visto";
        Log($"Iniciando actualización de estado: '{entryTitle}' (id={entryId}) -> {stateLabel} ({watchedDate:yyyy-MM-dd})");

        try
        {
            Directory.CreateDirectory(_cacheDirectory);
            _index ??= LoadSavedIndex();

            Log("Obteniendo token de acceso OAuth...");
            var accessToken = await _oauthClient.GetAccessTokenAsync(cancellationToken);

            DriveFileEntry remoteFile;
            if (!string.IsNullOrEmpty(_index?.EmdbFileId))
            {
                Log($"Verificando versión remota de emdb.dat (id={_index.EmdbFileId})...");
                remoteFile = await _driveApi.GetFileMetadataAsync(_index.EmdbFileId, accessToken, cancellationToken);
            }
            else
            {
                Log("Buscando emdb.dat en la carpeta raíz de Google Drive...");
                var rootChildren = await _driveApi.ListChildrenAsync(_rootFolderId, accessToken, cancellationToken);
                remoteFile = rootChildren.FirstOrDefault(f =>
                    !f.IsFolder && string.Equals(f.Name, "emdb.dat", StringComparison.OrdinalIgnoreCase))
                    ?? throw new FileNotFoundException("Could not find 'emdb.dat' in the configured Google Drive folder.");
            }

            Log($"emdb.dat remoto -> modifiedTime={remoteFile.ModifiedTime ?? "(desconocido)"}");
            Log($"emdb.dat local  -> existe={File.Exists(CachedDatPath)}, modifiedTime={_index?.EmdbModifiedTime ?? "(ninguno)"}");

            var needsPull = !File.Exists(CachedDatPath)
                || !string.Equals(_index?.EmdbModifiedTime, remoteFile.ModifiedTime, StringComparison.Ordinal);

            if (needsPull)
            {
                Log("El archivo remoto cambió o no existe en caché; descargando versión fresca antes de parchear...");
                await DownloadAtomicallyAsync(remoteFile.Id, accessToken, CachedDatPath, cancellationToken);
                Log($"emdb.dat descargado ({new FileInfo(CachedDatPath).Length:N0} bytes).");
            }

            var backupPath = Path.Combine(_cacheDirectory, "emdb.dat.bak");
            File.Copy(CachedDatPath, backupPath, overwrite: true);
            Log("Respaldo local guardado en emdb.dat.bak.");

            var originalBytes = await File.ReadAllBytesAsync(CachedDatPath, cancellationToken);
            Log($"Aplicando parche quirúrgico sobre emdb.dat ({originalBytes.Length:N0} bytes)...");
            var patchedBytes = EmdbWatchedPatcher.PatchWatchedStatus(originalBytes, entryId, watched, watchedDate);
            Log($"Parche validado con EmdbParser ({patchedBytes.Length:N0} bytes, BOM UTF-16 LE preservado).");

            Log($"Subiendo emdb.dat actualizado a Google Drive (PATCH fileId={remoteFile.Id})...");
            var uploaded = await _driveApi.UploadFileAsync(remoteFile.Id, accessToken, patchedBytes, cancellationToken: cancellationToken);
            Log($"Subida exitosa -> nuevo modifiedTime={uploaded.ModifiedTime ?? "(desconocido)"}");

            var tempPath = $"{CachedDatPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                await File.WriteAllBytesAsync(tempPath, patchedBytes, cancellationToken);
                File.Move(tempPath, CachedDatPath, overwrite: true);
            }
            catch
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }

                throw;
            }

            _index = new DriveCacheIndex
            {
                EmdbFileId = uploaded.Id,
                EmdbModifiedTime = uploaded.ModifiedTime,
                AssetFileIds = _index?.AssetFileIds ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            };
            SaveIndex(_index);

            var updatedEntry = _parser.Parse(new MemoryStream(patchedBytes, writable: false))
                .Entries.Single(e => e.Id == entryId);

            sw.Stop();
            Log($"Proceso completado en {sw.Elapsed.TotalSeconds:F2}s.");

            _logSink?.Record(new SyncLogEntry
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                Direction = SyncOperationDirection.Upload,
                Title = $"Estado actualizado: {entryTitle}",
                Succeeded = true,
                Summary = $"Marcado como {stateLabel} y subido a Google Drive ({sw.Elapsed.TotalSeconds:F1}s)",
                Details = log.ToString().TrimEnd(),
            });

            return updatedEntry;
        }
        catch (Exception ex)
        {
            sw.Stop();
            Log($"ERROR ({ex.GetType().Name}): {ex.Message}");
            _logSink?.Record(new SyncLogEntry
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                Direction = SyncOperationDirection.Upload,
                Title = $"Error al actualizar: {entryTitle}",
                Succeeded = false,
                Summary = ex.Message,
                Details = log.ToString().TrimEnd(),
            });
            throw;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<Stream?> OpenAssetStreamAsync(
        string subdirectory,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        if (!AssetPathGuard.IsSafeSegment(subdirectory) || !AssetPathGuard.IsSafeSegment(fileName))
        {
            return null;
        }

        var localPath = Path.Combine(_cacheDirectory, subdirectory, fileName);
        if (File.Exists(localPath))
        {
            return File.OpenRead(localPath);
        }

        _index ??= LoadSavedIndex();
        var assetKey = $"{subdirectory}/{fileName}";
        if (_index is null || !_index.AssetFileIds.TryGetValue(assetKey, out var fileId))
        {
            return null;
        }

        var fileLock = _downloadLocks.GetOrAdd(assetKey, _ => new SemaphoreSlim(1, 1));
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            if (File.Exists(localPath))
            {
                return File.OpenRead(localPath);
            }

            var accessToken = await _oauthClient.GetAccessTokenAsync(cancellationToken);
            await DownloadAtomicallyAsync(fileId, accessToken, localPath, cancellationToken);
            return File.Exists(localPath) ? File.OpenRead(localPath) : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            fileLock.Release();
        }
    }

    private async Task SyncMetadataAndDatabaseAsync(CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var log = new StringBuilder();
        void Log(string line) => log.AppendLine($"[{DateTimeOffset.Now:HH:mm:ss.fff}] {line}");

        Log($"Iniciando sincronización con Google Drive (carpeta: {_rootFolderId})");
        try
        {
            Directory.CreateDirectory(_cacheDirectory);

            Log("Obteniendo token de acceso OAuth...");
            var accessToken = await _oauthClient.GetAccessTokenAsync(cancellationToken);

            Log("Listando archivos de la carpeta raíz...");
            var rootChildren = await _driveApi.ListChildrenAsync(_rootFolderId, accessToken, cancellationToken);
            Log($"Encontrados {rootChildren.Count} elementos en raíz.");

            var emdbFile = rootChildren.FirstOrDefault(f =>
                !f.IsFolder && string.Equals(f.Name, "emdb.dat", StringComparison.OrdinalIgnoreCase))
                ?? throw new FileNotFoundException("Could not find 'emdb.dat' in the configured Google Drive folder.");

            Log($"emdb.dat remoto -> id={emdbFile.Id}, modifiedTime={emdbFile.ModifiedTime ?? "(desconocido)"}");
            Log($"emdb.dat local  -> existe={File.Exists(CachedDatPath)}, modifiedTime={_index?.EmdbModifiedTime ?? "(ninguno)"}");

            var needsDownload = !File.Exists(CachedDatPath)
                || !string.Equals(_index?.EmdbModifiedTime, emdbFile.ModifiedTime, StringComparison.Ordinal);

            if (needsDownload)
            {
                Log("Descargando emdb.dat desde Google Drive...");
                await DownloadAtomicallyAsync(emdbFile.Id, accessToken, CachedDatPath, cancellationToken);
                var bytes = File.Exists(CachedDatPath) ? new FileInfo(CachedDatPath).Length : 0;
                Log($"emdb.dat descargado ({bytes:N0} bytes).");
            }
            else
            {
                Log("emdb.dat ya está actualizado; no se requiere descarga.");
            }

            var assetMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var folderMap = rootChildren
                .Where(f => f.IsFolder)
                .ToDictionary(f => f.Name, f => f.Id, StringComparer.OrdinalIgnoreCase);

            foreach (var folderName in IndexedAssetFolders)
            {
                if (!folderMap.TryGetValue(folderName, out var folderId))
                {
                    continue;
                }

                var files = await _driveApi.ListChildrenAsync(folderId, accessToken, cancellationToken);
                var count = 0;
                foreach (var file in files)
                {
                    if (!file.IsFolder && AssetPathGuard.IsSafeSegment(file.Name))
                    {
                        assetMap[$"{folderName}/{file.Name}"] = file.Id;
                        count++;
                    }
                }

                Log($"Carpeta '{folderName}': {count} archivos indexados.");
            }

            _index = new DriveCacheIndex
            {
                EmdbFileId = emdbFile.Id,
                EmdbModifiedTime = emdbFile.ModifiedTime,
                AssetFileIds = assetMap,
            };

            SaveIndex(_index);
            sw.Stop();
            Log($"Sincronización completada en {sw.Elapsed.TotalSeconds:F2}s.");

            var summary = needsDownload
                ? $"emdb.dat descargado · {assetMap.Count} recursos indexados ({sw.Elapsed.TotalSeconds:F1}s)"
                : $"Sin cambios en emdb.dat · {assetMap.Count} recursos indexados ({sw.Elapsed.TotalSeconds:F1}s)";

            _logSink?.Record(new SyncLogEntry
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                Direction = SyncOperationDirection.Download,
                Title = "Sincronización con Google Drive",
                Succeeded = true,
                Summary = summary,
                Details = log.ToString().TrimEnd(),
            });
        }
        catch (Exception ex)
        {
            sw.Stop();
            Log($"ERROR ({ex.GetType().Name}): {ex.Message}");
            _logSink?.Record(new SyncLogEntry
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                Direction = SyncOperationDirection.Download,
                Title = "Sincronización con Google Drive",
                Succeeded = false,
                Summary = ex.Message,
                Details = log.ToString().TrimEnd(),
            });
            throw;
        }
    }

    private Task<Catalog> ParseCachedCatalogAsync(CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = File.OpenRead(CachedDatPath);
            return _parser.Parse(stream);
        }, cancellationToken);
    }

    private async Task DownloadAtomicallyAsync(
        string fileId,
        string accessToken,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        var dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tempPath = $"{destinationPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var fs = File.Create(tempPath))
            {
                await _driveApi.DownloadFileAsync(fileId, accessToken, fs, cancellationToken);
            }

            File.Move(tempPath, destinationPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }

            throw;
        }
    }

    private DriveCacheIndex? LoadSavedIndex()
    {
        if (!File.Exists(IndexPath))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(IndexPath);
            var loaded = JsonSerializer.Deserialize<DriveCacheIndex>(json);
            if (loaded is null)
            {
                return null;
            }

            return loaded with
            {
                AssetFileIds = new Dictionary<string, string>(
                    loaded.AssetFileIds,
                    StringComparer.OrdinalIgnoreCase),
            };
        }
        catch
        {
            return null;
        }
    }

    private void SaveIndex(DriveCacheIndex index)
    {
        var tempPath = $"{IndexPath}.tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(index));
        File.Move(tempPath, IndexPath, overwrite: true);
    }

    private sealed record DriveCacheIndex
    {
        [JsonPropertyName("emdb_file_id")]
        public string? EmdbFileId { get; init; }

        [JsonPropertyName("emdb_modified_time")]
        public string? EmdbModifiedTime { get; init; }

        [JsonPropertyName("asset_file_ids")]
        public Dictionary<string, string> AssetFileIds { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
