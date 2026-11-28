using System.Globalization;

namespace Modal.Services;

/// <summary>
/// Month and day names, and how dates are written, in each of Modal's languages. Modal runs without the system's
/// culture data (InvariantGlobalization: smaller, and the AppImage needs no ICU on Linux), so CultureInfo can't give
/// them: asking it for "es-ES" throws. Regional languages use their base language's ("es-US" is "es"), except where
/// a region writes them differently (Austria's "Jänner").
/// </summary>
public sealed class LanguageDates
{
    /// <summary>"Friday, 30 October 2026, 14:05": a date in full, with the time.</summary>
    public required string Full { get; init; }

    /// <summary>"30 Oct 2026".</summary>
    public required string Short { get; init; }

    /// <summary>"30 October 2026".</summary>
    public required string Long { get; init; }

    /// <summary>"Friday, 30 October" (a date this year).</summary>
    public required string DayMonth { get; init; }

    /// <summary>"October 2026".</summary>
    public required string MonthYear { get; init; }

    public required CultureInfo Culture { get; init; }

    private static readonly Dictionary<string, LanguageDates> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The dates of a language ("de-AT"), or null for English and any language without its own.</summary>
    public static LanguageDates? For(string? language)
    {
        if (language is null) return null;
        lock (Cache)
        {
            if (Cache.TryGetValue(language, out var known)) return known;
            var made = Make(language);
            if (made is not null) Cache[language] = made;
            return made;
        }
    }

    private static LanguageDates? Make(string language)
    {
        var code = language.Split('-')[0].ToLowerInvariant();
        return code switch
        {
            "es" => New("enero febrero marzo abril mayo junio julio agosto septiembre octubre noviembre diciembre",
                "ene feb mar abr may jun jul ago sept oct nov dic",
                "domingo lunes martes miércoles jueves viernes sábado", "dom lun mar mié jue vie sáb",
                full: "dddd, d 'de' MMMM 'de' yyyy, HH:mm", @short: "d MMM yyyy", @long: "d 'de' MMMM 'de' yyyy",
                dayMonth: "dddd, d 'de' MMMM", monthYear: "MMMM 'de' yyyy"),
            "fr" => New("janvier février mars avril mai juin juillet août septembre octobre novembre décembre",
                "janv. févr. mars avr. mai juin juil. août sept. oct. nov. déc.",
                "dimanche lundi mardi mercredi jeudi vendredi samedi", "dim. lun. mar. mer. jeu. ven. sam.",
                full: "dddd d MMMM yyyy 'à' HH:mm", @short: "d MMM yyyy", @long: "d MMMM yyyy",
                dayMonth: "dddd d MMMM", monthYear: "MMMM yyyy"),
            "de" => New(language.Equals("de-AT", StringComparison.OrdinalIgnoreCase)
                    ? "Jänner Februar März April Mai Juni Juli August September Oktober November Dezember"
                    : "Januar Februar März April Mai Juni Juli August September Oktober November Dezember",
                language.Equals("de-AT", StringComparison.OrdinalIgnoreCase)
                    ? "Jän. Feb. März Apr. Mai Juni Juli Aug. Sep. Okt. Nov. Dez."
                    : "Jan. Feb. März Apr. Mai Juni Juli Aug. Sept. Okt. Nov. Dez.",
                "Sonntag Montag Dienstag Mittwoch Donnerstag Freitag Samstag", "So. Mo. Di. Mi. Do. Fr. Sa.",
                full: "dddd, d. MMMM yyyy, HH:mm", @short: "d. MMM yyyy", @long: "d. MMMM yyyy",
                dayMonth: "dddd, d. MMMM", monthYear: "MMMM yyyy"),
            "pt" => New("janeiro fevereiro março abril maio junho julho agosto setembro outubro novembro dezembro",
                "jan. fev. mar. abr. mai. jun. jul. ago. set. out. nov. dez.",
                "domingo segunda-feira terça-feira quarta-feira quinta-feira sexta-feira sábado", "dom. seg. ter. qua. qui. sex. sáb.",
                full: "dddd, d 'de' MMMM 'de' yyyy, HH:mm", @short: "d MMM yyyy", @long: "d 'de' MMMM 'de' yyyy",
                dayMonth: "dddd, d 'de' MMMM", monthYear: "MMMM 'de' yyyy"),
            "hu" => New("január február március április május június július augusztus szeptember október november december",
                "jan. febr. márc. ápr. máj. jún. júl. aug. szept. okt. nov. dec.",
                "vasárnap hétfő kedd szerda csütörtök péntek szombat", "V H K Sze Cs P Szo",
                full: "yyyy. MMMM d., dddd, HH:mm", @short: "yyyy. MMM d.", @long: "yyyy. MMMM d.",
                dayMonth: "MMMM d., dddd", monthYear: "yyyy. MMMM"),
            "nl" => New("januari februari maart april mei juni juli augustus september oktober november december",
                "jan feb mrt apr mei jun jul aug sep okt nov dec",
                "zondag maandag dinsdag woensdag donderdag vrijdag zaterdag", "zo ma di wo do vr za",
                full: "dddd d MMMM yyyy, HH:mm", @short: "d MMM yyyy", @long: "d MMMM yyyy",
                dayMonth: "dddd d MMMM", monthYear: "MMMM yyyy"),
            "sv" => New("januari februari mars april maj juni juli augusti september oktober november december",
                "jan. feb. mars apr. maj juni juli aug. sep. okt. nov. dec.",
                "söndag måndag tisdag onsdag torsdag fredag lördag", "sön mån tis ons tors fre lör",
                full: "dddd d MMMM yyyy 'kl.' HH:mm", @short: "d MMM yyyy", @long: "d MMMM yyyy",
                dayMonth: "dddd d MMMM", monthYear: "MMMM yyyy"),
            // Czech, Slovak and Slovenian put a month after its day in the genitive ("30. října"), as .NET does
            // by itself when a pattern has the day.
            "cs" => New("leden únor březen duben květen červen červenec srpen září říjen listopad prosinec",
                "led úno bře dub kvě čvn čvc srp zář říj lis pro",
                "neděle pondělí úterý středa čtvrtek pátek sobota", "ne po út st čt pá so",
                full: "dddd d. MMMM yyyy, HH:mm", @short: "d. MMM yyyy", @long: "d. MMMM yyyy",
                dayMonth: "dddd d. MMMM", monthYear: "MMMM yyyy",
                genitive: "ledna února března dubna května června července srpna září října listopadu prosince"),
            "sk" => New("január február marec apríl máj jún júl august september október november december",
                "jan feb mar apr máj jún júl aug sep okt nov dec",
                "nedeľa pondelok utorok streda štvrtok piatok sobota", "ne po ut st št pi so",
                full: "dddd d. MMMM yyyy, HH:mm", @short: "d. MMM yyyy", @long: "d. MMMM yyyy",
                dayMonth: "dddd d. MMMM", monthYear: "MMMM yyyy",
                genitive: "januára februára marca apríla mája júna júla augusta septembra októbra novembra decembra"),
            "sl" => New("januar februar marec april maj junij julij avgust september oktober november december",
                "jan. feb. mar. apr. maj jun. jul. avg. sep. okt. nov. dec.",
                "nedelja ponedeljek torek sreda četrtek petek sobota", "ned. pon. tor. sre. čet. pet. sob.",
                full: "dddd, d. MMMM yyyy, HH:mm", @short: "d. MMM yyyy", @long: "d. MMMM yyyy",
                dayMonth: "dddd, d. MMMM", monthYear: "MMMM yyyy",
                genitive: "januarja februarja marca aprila maja junija julija avgusta septembra oktobra novembra decembra"),
            "bg" => New("януари февруари март април май юни юли август септември октомври ноември декември",
                "яну фев март апр май юни юли авг сеп окт ное дек",
                "неделя понеделник вторник сряда четвъртък петък събота", "нд пн вт ср чт пт сб",
                full: "dddd, d MMMM yyyy 'г.', HH:mm", @short: "d MMM yyyy 'г.'", @long: "d MMMM yyyy 'г.'",
                dayMonth: "dddd, d MMMM", monthYear: "MMMM yyyy 'г.'"),
            _ => null,
        };
    }

    private static LanguageDates New(string months, string shortMonths, string days, string shortDays,
        string full, string @short, string @long, string dayMonth, string monthYear, string? genitive = null)
    {
        // A writable copy of the invariant culture (the only one there is) with this language's names. Months come in
        // 13 (the last empty, for 13-month calendars); the genitive ones default to English unless given.
        static string[] Thirteen(string names) => names.Split(' ').Append("").ToArray();
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        var format = culture.DateTimeFormat;
        format.MonthNames = Thirteen(months);
        format.AbbreviatedMonthNames = Thirteen(shortMonths);
        format.MonthGenitiveNames = Thirteen(genitive ?? months);
        format.AbbreviatedMonthGenitiveNames = Thirteen(shortMonths);
        format.DayNames = days.Split(' ');
        format.AbbreviatedDayNames = shortDays.Split(' ');
        format.ShortestDayNames = shortDays.Split(' ');
        return new LanguageDates
        {
            Culture = culture, Full = full, Short = @short, Long = @long, DayMonth = dayMonth, MonthYear = monthYear,
        };
    }
}
