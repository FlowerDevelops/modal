using System.Text.RegularExpressions;
using Modal.Core.Util;

namespace Modal.Core.Minecraft;

/// <summary>Launch features that rules in version files can test for.</summary>
public sealed class LaunchFeatures
{
    public bool IsDemoUser { get; init; }
    public bool HasCustomResolution { get; init; }

    public bool Get(string feature) => feature switch
    {
        "is_demo_user" => IsDemoUser,
        "has_custom_resolution" => HasCustomResolution,
        _ => false, // quick play and anything newer are not used by Modal
    };
}

/// <summary>Implements Mojang's rule semantics: the last matching rule decides; no rules means allowed.</summary>
public static class RuleEvaluator
{
    public static bool IsAllowed(IReadOnlyList<Rule>? rules, LaunchFeatures? features = null)
    {
        if (rules is null || rules.Count == 0) return true;

        var allowed = false;
        foreach (var rule in rules)
        {
            if (Matches(rule, features))
                allowed = string.Equals(rule.Action, "allow", StringComparison.OrdinalIgnoreCase);
        }
        return allowed;
    }

    private static bool Matches(Rule rule, LaunchFeatures? features)
    {
        if (rule.Os is { } os)
        {
            if (os.Name is not null && !string.Equals(os.Name, OsInfo.MojangName, StringComparison.OrdinalIgnoreCase))
                return false;
            if (os.Arch is not null && !OsInfo.MatchesArch(os.Arch))
                return false;
            if (os.Version is not null)
            {
                try
                {
                    if (!Regex.IsMatch(OsInfo.Version, os.Version)) return false;
                }
                catch (ArgumentException)
                {
                    return false;
                }
            }
        }

        if (rule.Features is not null)
        {
            foreach (var (name, required) in rule.Features)
            {
                if ((features?.Get(name) ?? false) != required) return false;
            }
        }

        return true;
    }
}
