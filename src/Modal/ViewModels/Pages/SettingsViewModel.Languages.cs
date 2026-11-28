using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Services;

namespace Modal.ViewModels.Pages;

/// <summary>
/// Settings › Languages: US or UK English (the same words, spelt their way), Spanish or French (Translation), each
/// shown by its flag; a search over their names.
/// </summary>
public sealed partial class SettingsViewModel
{
    public IReadOnlyList<LanguageChoice> Languages { get; } = new[]
    {
        new LanguageChoice("en-US", "US", "English", "English (United States)", "american us usa united states america en-us"),
        new LanguageChoice("en-GB", "GB", "English", "English (United Kingdom)", "british uk gb great britain united kingdom england en-gb"),
        new LanguageChoice("es-ES", "ES", "Español", "Spanish (Spain)", "spanish espanol español castellano spain españa es-es"),
        new LanguageChoice("es-US", "US", "Español", "Spanish (United States)", "spanish espanol español latino latinoamericano usa estados unidos es-us"),
        new LanguageChoice("fr-FR", "FR", "Français", "French (France)", "french francais français france fr-fr"),
        new LanguageChoice("fr-CA", "CA", "Français", "French (Canada)", "french francais français canadian canadien québec quebec canada fr-ca"),
        new LanguageChoice("de-DE", "DE", "Deutsch", "German (Germany)", "german deutsch germany deutschland de-de"),
        new LanguageChoice("de-AT", "AT", "Deutsch", "German (Austria)", "german deutsch austrian österreich osterreich austria de-at"),
        new LanguageChoice("de-CH", "CH", "Deutsch", "German (Switzerland)", "german deutsch swiss schweiz suisse switzerland de-ch"),
        new LanguageChoice("pt-PT", "PT", "Português", "Portuguese (Portugal)", "portuguese portugues português portugal pt-pt"),
        new LanguageChoice("pt-BR", "BR", "Português", "Portuguese (Brazil)", "portuguese portugues português brazilian brasileiro brasil brazil pt-br"),
        new LanguageChoice("hu-HU", "HU", "Magyar", "Hungarian (Hungary)", "hungarian magyar magyarország hungary hu-hu", partial: true),
        new LanguageChoice("nl-NL", "NL", "Nederlands", "Dutch (Netherlands)", "dutch nederlands holland nederland netherlands nl-nl", partial: true),
        new LanguageChoice("sv-SE", "SE", "Svenska", "Swedish (Sweden)", "swedish svenska sverige sweden sv-se", partial: true),
        new LanguageChoice("sv-FI", "FI", "Svenska", "Swedish (Finland)", "swedish svenska finland suomi finlandssvenska sv-fi", partial: true),
        new LanguageChoice("cs-CZ", "CZ", "Čeština", "Czech (Czechia)", "czech cestina čeština česko czechia czech republic cs-cz", partial: true),
        new LanguageChoice("bg-BG", "BG", "Български", "Bulgarian (Bulgaria)", "bulgarian balgarski български българия bulgaria bg-bg", partial: true),
        new LanguageChoice("sk-SK", "SK", "Slovenčina", "Slovak (Slovakia)", "slovak slovencina slovenčina slovensko slovakia sk-sk", partial: true),
        new LanguageChoice("sl-SI", "SI", "Slovenščina", "Slovenian (Slovenia)", "slovenian slovene slovenscina slovenščina slovenija slovenia sl-si", partial: true),
    };

    /// <summary>The languages the search leaves (all of them while it's empty).</summary>
    public ObservableCollection<LanguageChoice> ShownLanguages { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoLanguageMatches))]
    private string _languageSearch = "";

    public bool NoLanguageMatches => ShownLanguages.Count == 0;

    partial void OnLanguageSearchChanged(string value) => FilterLanguages();

    private void FilterLanguages()
    {
        var q = LanguageSearch.Trim();
        var shown = Languages.Where(l => q.Length == 0 || l.Matches(q)).ToList();
        if (shown.SequenceEqual(ShownLanguages)) return;
        ShownLanguages.Clear();
        foreach (var language in shown) ShownLanguages.Add(language);
        OnPropertyChanged(nameof(NoLanguageMatches));
    }

    /// <summary>The language in use, as saved (none saved yet: the English this PC suggests).</summary>
    private string CurrentLanguageCode => Translation.Current ?? Spelling.ToSetting(Spelling.Current);

    [RelayCommand]
    private void PickLanguage(LanguageChoice choice)
    {
        S.Language = choice.Code;
        Save();
        // Every word on screen changes with it (OnSpellingChanged, and Translation for what's shown)
        Translation.Use(choice.Code);
        Spelling.Use(Spelling.FromSetting(choice.Code));
        OnSpellingChanged();
    }

    private void OnSpellingChanged()
    {
        foreach (var language in Languages) language.IsSelected = language.Code == CurrentLanguageCode;
        foreach (var section in Sections) section.Respell();
        OnPropertyChanged(nameof(HeaderSubtitle));
    }
}

/// <summary>
/// One of the languages: its flag, its own name, its name in English (shown in the language in use), and other words
/// it goes by (for the search).
/// </summary>
public sealed partial class LanguageChoice(string code, string country, string name, string region, string alsoKnownAs, bool partial = false)
    : ObservableObject
{
    /// <summary>Translated only on Home and Instances so far (the rest of Modal shows in English).</summary>
    public bool IsPartial { get; } = partial;

    /// <summary>As saved in the settings: "en-US", "en-GB", "es-ES", "fr-FR".</summary>
    public string Code { get; } = code;

    /// <summary>Whose flag it shows ("US", "GB", "ES", "FR").</summary>
    public string Country { get; } = country;

    public string Name { get; } = name;
    public string Region { get; } = region;

    [ObservableProperty]
    private bool _isSelected = code == (Translation.Current ?? Spelling.ToSetting(Spelling.Current));

    /// <summary>Every word of the search is in its names or the names it goes by ("british", "español").</summary>
    public bool Matches(string query)
    {
        var haystack = $"{Name} {Region} {Translation.Text(Region)} {alsoKnownAs}";
        return query.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => haystack.Split(' ', '(', ')').Any(w => w.StartsWith(word, StringComparison.CurrentCultureIgnoreCase)));
    }
}
