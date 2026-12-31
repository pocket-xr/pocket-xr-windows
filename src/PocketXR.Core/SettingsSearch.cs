using System;
using System.Collections.Generic;
using System.Linq;

namespace PocketXR.Core;

/// <summary>One thing the settings search can find: its name, the card it is in, and every other word on it.
/// [Heading] is a card's own name, which comes after a setting that fits as well.</summary>
public sealed record SettingsEntry(string Title, string Card, string Words, bool Heading = false);

/// <summary>
/// Finding a setting by typing (Pierre Zammit's wish, 31 December 2026). Every word typed must be found; a name counts
/// for more than the words under it. The entries are read off the panes themselves (SettingsFinder), so a new setting
/// is found without being listed anywhere.
/// </summary>
public static class SettingsSearch
{
    /// <summary>Other words people use, as (typed, stands for). The app's own words are British.</summary>
    private static readonly (string Typed, string Means)[] SameAs =
    {
        ("recenter", "recentre"), ("center", "centre"), ("color", "colour"), ("still", "dead"), ("lock", "zone"),
        ("deadzone", "zone"), ("shake", "zone"), ("jitter", "zone"), ("drifting", "drift"), ("creep", "drift"),
        ("monitor", "screen"), ("display", "screen"), ("hotkey", "shortcut"), ("hotkeys", "shortcut"),
        ("gamepad", "controller"), ("gesture", "pinch"), ("gestures", "pinch"),
        ("vignette", "fade"), ("feather", "fade"), ("latency", "delay"), ("lag", "delay"), ("startup", "sign"),
    };

    /// <summary>The indexes of the entries that fit [query], the best first; none for an empty one.</summary>
    public static List<int> Find(IReadOnlyList<SettingsEntry> entries, string query)
    {
        List<string> typed = Split(query);
        var found = new List<(int Index, int Score)>();
        if (typed.Count == 0) return new List<int>();
        for (int i = 0; i < entries.Count; i++)
        {
            List<string> title = Split(entries[i].Title), card = Split(entries[i].Card), words = Split(entries[i].Words);
            int sum = 0;
            foreach (string t in typed)
            {
                int best = Score(t, title, card, words);
                foreach ((string from, string means) in SameAs)
                    // Half a word is enough for the other word too, from four letters on.
                    if (from == t || (t.Length >= 4 && from.StartsWith(t, StringComparison.Ordinal))) best = Math.Max(best, Score(means, title, card, words) - 1);
                if (best <= 0) { sum = 0; break; }
                sum += best;
            }
            // Of two that fit alike, the one named with fewer words is nearer to what was typed.
            if (sum > 0) found.Add((i, sum * 20 - Math.Min(title.Count, 9) - (entries[i].Heading ? 10 : 0)));
        }
        return found.OrderByDescending(f => f.Score).ThenBy(f => f.Index).Select(f => f.Index).ToList();
    }

    private static int Score(string t, List<string> title, List<string> card, List<string> words)
    {
        if (title.Contains(t)) return 12;
        if (title.Exists(w => w.StartsWith(t, StringComparison.Ordinal))) return 10;
        if (card.Exists(w => w.StartsWith(t, StringComparison.Ordinal))) return 6;
        if (t.Length >= 5 && title.Exists(w => OneOff(t, w))) return 5;
        if (t.Length >= 2 && words.Exists(w => w.StartsWith(t, StringComparison.Ordinal))) return 3;
        return 0;
    }

    /// <summary>One letter wrong, missing or too many, or two swapped; [w] may go on beyond what was typed.</summary>
    private static bool OneOff(string t, string w)
    {
        int i = 0;
        while (i < t.Length && i < w.Length && t[i] == w[i]) i++;
        if (i == 0) return false;
        string a = t[i..], b = w[Math.Min(i, w.Length)..];
        bool Rest(int skipTyped, int skipWord) => a.Length >= skipTyped && b.Length >= skipWord
            && b[skipWord..].StartsWith(a[skipTyped..], StringComparison.Ordinal);
        return Rest(1, 1) || Rest(1, 0) || Rest(0, 1)
            || (a.Length >= 2 && b.Length >= 2 && a[0] == b[1] && a[1] == b[0] && Rest(2, 2));
    }

    private static List<string> Split(string text)
    {
        var list = new List<string>();
        int start = -1;
        for (int i = 0; i <= text.Length; i++)
        {
            bool part = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (part && start < 0) start = i;
            if (part || start < 0) continue;
            list.Add(text[start..i].ToLowerInvariant());
            start = -1;
        }
        return list;
    }
}
