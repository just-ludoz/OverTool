using System.Globalization;

namespace OverTool.Core.Localization;

/// <summary>Traduzioni IT / EN. Le chiavi mancanti in italiano ripiegano sull'inglese.</summary>
public static class Loc
{
    private static readonly Dictionary<string, Dictionary<string, string>> Tables = Build();
    private static string _lang = DefaultLang();

    public static event Action? Changed;

    public static string Lang
    {
        get => _lang;
        set
        {
            value = Tables.ContainsKey(value) ? value : "en";
            if (value == _lang) return;
            _lang = value;
            Changed?.Invoke();
        }
    }

    public static string DefaultLang() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("it", StringComparison.OrdinalIgnoreCase) ? "it" : "en";

    public static string T(string key)
    {
        if (Tables[_lang].TryGetValue(key, out var s) && s.Length > 0) return s;
        return Tables["en"].TryGetValue(key, out var e) ? e : key;
    }

    public static bool Has(string key) => Tables["en"].ContainsKey(key);

    private static Dictionary<string, Dictionary<string, string>> Build()
    {
        var it = new Dictionary<string, string>(Strings.It);
        var en = new Dictionary<string, string>(Strings.En);
        foreach (var (k, v) in StringsExtra.It) it[k] = v;
        foreach (var (k, v) in StringsExtra.En) en[k] = v;
        return new() { ["it"] = it, ["en"] = en };
    }
}
