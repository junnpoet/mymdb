using System;
using System.Collections.Frozen;
using System.Collections.Generic;

namespace MyMdb.app.Services;

internal static class SpanishLabels
{
    private static readonly FrozenDictionary<string, string> Genres =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Action"] = "Acción",
            ["Adventure"] = "Aventura",
            ["Animation"] = "Animación",
            ["Comedy"] = "Comedia",
            ["Crime"] = "Crimen",
            ["Documentary"] = "Documental",
            ["Drama"] = "Drama",
            ["Family"] = "Familia",
            ["Fantasy"] = "Fantasía",
            ["History"] = "Histórica",
            ["Horror"] = "Terror",
            ["Music"] = "Música",
            ["Mystery"] = "Misterio",
            ["Romance"] = "Romance",
            ["Sci-Fi"] = "Ciencia ficción",
            ["Thriller"] = "Suspenso",
            ["War"] = "Bélica",
            ["Western"] = "Western",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, string> Languages =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["English"] = "Inglés",
            ["Spanish"] = "Español",
            ["French"] = "Francés",
            ["German"] = "Alemán",
            ["Italian"] = "Italiano",
            ["Japanese"] = "Japonés",
            ["Korean"] = "Coreano",
            ["Mandarin"] = "Mandarín",
            ["Portuguese"] = "Portugués",
            ["Russian"] = "Ruso",
            ["Cantonese"] = "Cantonés",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, string> Countries =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["AR"] = "Argentina",
            ["AU"] = "Australia",
            ["BE"] = "Bélgica",
            ["BO"] = "Bolivia",
            ["BR"] = "Brasil",
            ["CA"] = "Canadá",
            ["CH"] = "Suiza",
            ["CL"] = "Chile",
            ["CN"] = "China",
            ["CO"] = "Colombia",
            ["CU"] = "Cuba",
            ["CZ"] = "República Checa",
            ["DE"] = "Alemania",
            ["DK"] = "Dinamarca",
            ["DO"] = "República Dominicana",
            ["EC"] = "Ecuador",
            ["ES"] = "España",
            ["FI"] = "Finlandia",
            ["FR"] = "Francia",
            ["GB"] = "Reino Unido",
            ["GR"] = "Grecia",
            ["HK"] = "Hong Kong",
            ["HU"] = "Hungría",
            ["IE"] = "Irlanda",
            ["IL"] = "Israel",
            ["IN"] = "India",
            ["IR"] = "Irán",
            ["IT"] = "Italia",
            ["JP"] = "Japón",
            ["KR"] = "Corea del Sur",
            ["LB"] = "Líbano",
            ["LT"] = "Lituania",
            ["MX"] = "México",
            ["NL"] = "Países Bajos",
            ["NO"] = "Noruega",
            ["NZ"] = "Nueva Zelanda",
            ["PE"] = "Perú",
            ["PL"] = "Polonia",
            ["PT"] = "Portugal",
            ["PY"] = "Paraguay",
            ["RU"] = "Rusia",
            ["SE"] = "Suecia",
            ["SU"] = "Unión Soviética",
            ["TH"] = "Tailandia",
            ["TR"] = "Turquía",
            ["TW"] = "Taiwán",
            ["US"] = "Estados Unidos",
            ["UY"] = "Uruguay",
            ["VE"] = "Venezuela",
            ["ZA"] = "Sudáfrica",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static string Genre(string canonical) =>
        Genres.TryGetValue(canonical, out var label) ? label : canonical;

    public static string Language(string canonical) =>
        Languages.TryGetValue(canonical, out var label) ? label : canonical;

    public static string Country(string code) =>
        Countries.TryGetValue(code, out var label) ? label : code;
}
