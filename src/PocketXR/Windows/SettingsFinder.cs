using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PocketXR.Core;
using PocketXR.Ui;

namespace PocketXR.Windows;

/// <summary>
/// The search in Settings: the box in the sidebar, the list of what it found, and going to a setting. What can be found
/// is read off the panes' own rows (their names and words), so nothing has to be listed twice. The matching is
/// SettingsSearch, in the core.
/// </summary>
public static class SettingsFinder
{
    /// <summary>One row of a pane that can be found. [Row] is the row itself, to scroll to.</summary>
    public sealed record Place(SettingsPane Pane, SettingsEntry Entry, FrameworkElement Row);

    /// <summary>A row's name is short; a longer text is words that belong to the row above it.</summary>
    private const int LongestName = 70, MostShown = 12;

    // MARK: reading the panes

    /// <summary>Every row of every pane, read from panes made for the purpose and shown nowhere.</summary>
    public static List<Place> All(SettingsStore store, AppState state, IAppActions actions)
    {
        var all = new List<Place>();
        foreach (SettingsPane pane in SettingsPaneExt.AllCases)
        {
            var binder = new Binder();
            all.AddRange(Read(pane, SettingsPanes.Build(pane, store, state, actions, binder, new SettingsShow()).ToList()));
        }
        return all;
    }

    /// <summary>The rows of one pane's [cards] that show now.</summary>
    public static List<Place> Read(SettingsPane pane, IEnumerable<FrameworkElement> cards)
    {
        var places = new List<Place>();
        foreach (FrameworkElement given in cards)
        {
            FrameworkElement card = given;
            // A card that is made again when something changes sits in a plain border.
            while (card is Border { Child: FrameworkElement inside } && inside is not TextBlock) card = inside;
            if (card.Visibility != Visibility.Visible || card is not StackPanel { Children.Count: > 0 } outer
                || outer.Children[^1] is not Border { Child: StackPanel inner }) continue;
            string heading = outer.Children[0] is TextBlock head ? head.Text : "";
            if (heading.Length > 0) places.Add(new Place(pane, new SettingsEntry(heading, pane.Title(), "", Heading: true), card));
            foreach (UIElement child in inner.Children)
            {
                if (child is Kit.DividerMark || child is not FrameworkElement row || row.Visibility != Visibility.Visible) continue;
                var texts = new List<string>();
                Texts(row, texts);
                if (texts.Count == 0) continue;
                if (row is TextBlock || texts[0].Length > LongestName)
                {
                    if (places.Count == 0 || places[^1].Pane != pane || (heading.Length > 0 && places[^1].Entry.Card != heading && places[^1].Row != card)) continue;
                    Place above = places[^1];
                    places[^1] = above with { Entry = above.Entry with { Words = above.Entry.Words + " " + string.Join(" ", texts) } };
                    continue;
                }
                places.Add(new Place(pane, new SettingsEntry(texts[0], heading, string.Join(" ", texts.Skip(1))), row));
            }
        }
        return places;
    }

    /// <summary>The words in [from], in the order they stand, without the icons.</summary>
    private static void Texts(DependencyObject from, List<string> to)
    {
        if (from is UIElement { Visibility: not Visibility.Visible }) return;
        if (from is TextBlock t)
        {
            string text = t.Text.Trim();
            // The icon face's glyphs are in the private use area.
            if (text.Length > 0 && !(text[0] >= '\uE000' && text[0] <= '\uF8FF')) to.Add(text);
            return;
        }
        foreach (object child in LogicalTreeHelper.GetChildren(from))
            if (child is DependencyObject d) Texts(d, to);
    }

    // MARK: the box

    /// <summary>The box in the sidebar. Enter opens the first of what it found, Esc empties it.</summary>
    public static FrameworkElement Box(SettingsNavigation navigation)
    {
        var box = new TextBox { Height = 32, MaxLength = 60, Text = navigation.Query, Padding = new Thickness(0) };
        AutomationProperties.SetName(box, "Search settings");
        TextBlock icon = Kit.Icon(SettingsGlyph.Search, 12, Theme.Ink3);
        TextBlock hint = Kit.Text("Search", 14, Theme.Ink3, wrap: false);
        var over = new StackPanel { Orientation = Orientation.Horizontal, IsHitTestVisible = false, Margin = new Thickness(10, 0, 0, 1) };
        hint.Margin = new Thickness(7, 0, 0, 0);
        hint.VerticalAlignment = VerticalAlignment.Center;
        over.Children.Add(icon);
        over.Children.Add(hint);
        void Hint() => over.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Hint();
        box.TextChanged += (_, _) =>
        {
            Hint();
            navigation.Search(box.Text);
        };
        navigation.Changed += () =>
        {
            if (box.Text != navigation.Query) box.Text = navigation.Query;
        };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && box.Text.Length > 0) navigation.Search("");
            else if (e.Key == Key.Enter) navigation.OpenFirst?.Invoke();
            else if (e.Key == Key.Down && navigation.FocusFirst != null) navigation.FocusFirst();
            else return;
            e.Handled = true;
        };
        navigation.FocusSearch = () =>
        {
            box.Focus();
            box.SelectAll();
        };
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        grid.Children.Add(box);
        grid.Children.Add(over);
        return grid;
    }

    // MARK: what it found

    /// <summary>The cards of the results for the words typed.</summary>
    public static IEnumerable<FrameworkElement> Results(List<Place> places, SettingsNavigation navigation)
    {
        List<Place> found = SettingsSearch.Find(places.Select(p => p.Entry).ToList(), navigation.Query)
            .Select(i => places[i]).Take(MostShown).ToList();
        var rows = new List<UIElement?>();
        var buttons = new List<ResultRow>();
        foreach (Place place in found)
        {
            if (rows.Count > 0) rows.Add(Kit.Divider());
            var button = new ResultRow(place);
            button.Click += () => navigation.Go(place.Pane, place.Entry);
            int index = buttons.Count;
            button.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Down && index + 1 < buttons.Count) buttons[index + 1].Focus();
                else if (e.Key == Key.Up && index > 0) buttons[index - 1].Focus();
                else if (e.Key == Key.Up) navigation.FocusSearch?.Invoke();
                else if (e.Key == Key.Escape) navigation.Search("");
                else if (e.Key != Key.Down) return;
                e.Handled = true;
            };
            buttons.Add(button);
            rows.Add(button);
        }
        navigation.OpenFirst = found.Count > 0 ? () => navigation.Go(found[0].Pane, found[0].Entry) : null;
        navigation.FocusFirst = buttons.Count > 0 ? () => buttons[0].Focus() : null;
        if (found.Count == 0) rows.Add(Kit.Note("Nothing here is called that. Try another word, or fewer letters."));
        yield return Kit.Card(null, rows.ToArray());
    }

    private sealed class ResultRow : Press
    {
        private readonly Border hover;

        public ResultRow(Place place)
        {
            string where = place.Entry.Card.Length > 0 && place.Entry.Card != place.Pane.Title()
                ? $"{place.Pane.Title()}, under {place.Entry.Card}" : place.Pane.Title();
            Label = $"{place.Entry.Title}, {where}";
            hover = new Border { Background = Theme.GlassHover, Opacity = 0, CornerRadius = new CornerRadius(Theme.CardRadius) };
            TextBlock icon = Kit.Icon(place.Pane.Symbol(), 14, Theme.Ink2);
            icon.Width = 20;
            icon.TextAlignment = TextAlignment.Center;
            var g = new Grid();
            g.Children.Add(hover);
            g.Children.Add(new SettingsRow(place.Entry.Title, where, null, icon));
            Child = g;
        }

        protected override void Restyle() => hover.Opacity = Ring ? 1 : Hover ? 0.7 : 0;
    }

    // MARK: going there

    /// <summary>Scrolls a pane just opened to the row of [entry] and lights it for a moment.</summary>
    public static void Reveal(SettingsPane pane, IReadOnlyList<FrameworkElement> cards, SettingsEntry entry)
    {
        FrameworkElement? row = Read(pane, cards).FirstOrDefault(p => p.Entry.Title == entry.Title && p.Entry.Card == entry.Card)?.Row;
        if (row == null) return;
        // Once it is laid out: before that there is nowhere to scroll to.
        row.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            row.BringIntoView(new Rect(0, -60, Math.Max(row.ActualWidth, 1), row.ActualHeight + 120));
            var light = new SolidColorBrush(Theme.C(Look.Accent)) { Opacity = 0 };
            if (row is Panel panel) panel.Background = light;
            else if (row is Border border && border.Background == null) border.Background = light;
            else return;
            var glow = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            glow.KeyFrames.Add(new LinearDoubleKeyFrame(0.32, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.25))));
            glow.KeyFrames.Add(new LinearDoubleKeyFrame(0.32, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.6))));
            glow.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.4))));
            light.BeginAnimation(Brush.OpacityProperty, glow);
        });
    }
}
