using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OverTool.App.Controls;
using OverTool.Core.Ai;
using OverTool.Core.Infrastructure;
using OverTool.Core.Localization;
using OverTool.Core.Monitoring;

namespace OverTool.App.Pages;

internal static class AiUi
{
    public static Brush ColorOf(Severity s) => s switch
    {
        Severity.Good => Theme.Mint,
        Severity.Info => Theme.Ice,
        Severity.Tip => Theme.Gold,
        Severity.Warning => Theme.Orange,
        _ => Theme.Red,
    };

    /// <summary>Riga di un suggerimento: barra colorata, titolo, testo e (se utile) pulsante per aprire la pagina giusta.</summary>
    public static UIElement Row(Insight i, Action<string> go)
    {
        var color = ColorOf(i.Severity);
        var g = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new Border { Width = 4, Background = color, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 1, 12, 1) });
        var col = UI.V(UI.T(i.Title, 13.5, Theme.Text, bold: true, wrap: true), UI.Dim(i.Text, 12.5).M(0, 3, 0, 0));
        Grid.SetColumn(col, 1);
        g.Children.Add(col);
        if (i.Page is { } page)
        {
            var b = new ActionButton(Loc.T("ai_open")) { Accent = color, ButtonHeight = 28, PadX = 14, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
            b.Click += () => go(page);
            Grid.SetColumn(b, 2);
            g.Children.Add(b);
        }
        return g;
    }

    public static string Signature(IEnumerable<Insight> list) => string.Join("|", list.Select(i => i.Key + ":" + string.Join(",", i.Args)));
}

/// <summary>Assistente AI: analisi locale sempre attiva e chat facoltativa con Claude (chiave API dell'utente).</summary>
public sealed class AiPage : PageBase
{
    private readonly AppServices _s;
    private readonly Gauge _score = new() { Diameter = 170, Caption = "", HigherIsBetter = true, Warn = 40, Crit = 70, Unit = "" };
    private readonly StackPanel _insights = new();
    private readonly StackPanel _transcript = new();
    private readonly ScrollViewer _scroll;
    private readonly TextBox _input = new();
    private readonly ActionButton _send;
    private readonly PasswordBox _key = new();
    private readonly TextBox _model = new();
    private readonly TextBlock _keyState = UI.T("", 12, Theme.Mint, wrap: true);
    private readonly StackPanel _events = new();
    private readonly List<ChatMessage> _history = new();
    private List<Insight> _list = new();
    private string _sig = "", _evSig = "";
    private DateTime _lastAnalysis = DateTime.MinValue;
    private CancellationTokenSource? _cts;
    private Border? _thinking;
    private bool _busy;

    public AiPage(AppServices s)
    {
        _s = s;
        _score.Caption = Loc.T("ai_score");

        // ---- punteggio + analisi locale
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var scoreCard = UI.Card(_score, "ai_score", Theme.BrandGradient(), pad: 22);
        scoreCard.VerticalAlignment = VerticalAlignment.Top;
        top.Children.Add(scoreCard);
        var insightsCard = UI.Card(_insights, "ai_insights", Theme.Ice);
        Grid.SetColumn(insightsCard, 1);
        top.Children.Add(insightsCard);
        Body.Children.Add(top);

        // ---- chat
        _scroll = new ScrollViewer
        {
            Content = _transcript, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, MaxHeight = 380, MinHeight = 90,
        };
        Style(_input);
        _input.ToolTip = Loc.T("ai_chat_ph");
        _input.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            _ = SendAsync(_input.Text);
        };
        _send = new ActionButton(Loc.T("ai_send"), solid: true) { VerticalAlignment = VerticalAlignment.Stretch };
        _send.Click += () => _ = SendAsync(_input.Text);

        var inputRow = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        inputRow.Children.Add(_input);
        _send.Margin = new Thickness(10, 0, 0, 0);
        Grid.SetColumn(_send, 1);
        inputRow.Children.Add(_send);

        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        foreach (var k in new[] { "ai_q1", "ai_q2", "ai_q3", "ai_q4" })
        {
            string text = Loc.T(k);
            var b = new ActionButton(text) { Accent = Theme.Silver, ButtonHeight = 30, PadX = 14, Margin = new Thickness(0, 0, 8, 6) };
            b.Click += () => _ = SendAsync(text, offlineSummary: k == "ai_q1");
            chips.Children.Add(b);
        }
        var clear = new ActionButton(Loc.T("ai_clear")) { Accent = Theme.Orange, ButtonHeight = 30, PadX = 14, Margin = new Thickness(0, 0, 8, 6) };
        clear.Click += NewChat;
        chips.Children.Add(clear);

        var chat = UI.V(chips, new Border
        {
            Background = Theme.Card2, BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 12, 12, 2), Child = _scroll,
        }, inputRow);
        Body.Children.Add(UI.Card(chat, "ai_chat", Theme.BrandGradient()));
        AddBubble(false, Loc.T("ai_welcome"));

        // ---- impostazioni AI + eventi
        Style(_model);
        _model.Text = _s.Settings.Ai.Model;
        _model.Width = 260;
        _model.HorizontalAlignment = HorizontalAlignment.Left;
        _model.LostFocus += (_, _) =>
        {
            var m = _model.Text.Trim();
            if (m.Length > 0) { _s.Settings.Ai.Model = m; _s.Save(); }
        };
        _key.Background = Theme.Card2; _key.Foreground = Theme.Text; _key.CaretBrush = Theme.Yellow; _key.BorderBrush = Theme.Line2;
        _key.FontSize = 13; _key.Padding = new Thickness(10, 7, 10, 7); _key.Width = 340; _key.HorizontalAlignment = HorizontalAlignment.Left;

        var save = new ActionButton(Loc.T("ai_key_save"), solid: true) { ButtonHeight = 32 };
        save.Click += SaveKey;
        var remove = new ActionButton(Loc.T("ai_key_remove")) { ButtonHeight = 32, Accent = Theme.Red };
        remove.Click += RemoveKey;
        var procs = new ToggleSwitch { IsOn = _s.Settings.Ai.SendProcessNames, Accent = Theme.Mint };
        procs.Changed += () => { _s.Settings.Ai.SendProcessNames = procs.IsOn; _s.Save(); };

        var setup = UI.V(
            UI.Dim(Loc.T("ai_setup_desc"), 12.5),
            UI.Dim(Loc.T("ai_key")).M(0, 12, 0, 4), _key,
            UI.Dim(Loc.T("ai_model")).M(0, 10, 0, 4), _model,
            UI.H(save.M(0, 0, 8, 0), remove).M(0, 12, 0, 6), _keyState,
            UI.ToggleRow(procs, Loc.T("ai_procs")).M(0, 8, 0, 0),
            UI.T(Loc.T("ai_privacy"), 11.5, Theme.Mute, wrap: true).M(0, 6, 0, 0));
        UpdateKeyState();
        Body.Children.Add(UI.Cols(2, UI.Card(setup, "ai_setup_title"), UI.Card(_events, "ai_events")));
    }

    private static void Style(TextBox t)
    {
        t.Background = Theme.Card2; t.Foreground = Theme.Text; t.CaretBrush = Theme.Yellow; t.BorderBrush = Theme.Line2;
        t.FontSize = 13; t.Padding = new Thickness(10, 8, 10, 8); t.VerticalContentAlignment = VerticalAlignment.Center;
    }

    private bool HasKey => !string.IsNullOrEmpty(_s.Settings.Ai.KeyProtected);

    private void UpdateKeyState() => _keyState.Text = HasKey ? "✓ " + Loc.T("ai_key_set") : "";

    private void SaveKey()
    {
        var plain = _key.Password.Trim();
        if (plain.Length == 0) return;
        var enc = Dpapi.Protect(plain);
        if (enc is null) { UI.Warn(Loc.T("ai_err_other") + "DPAPI"); return; }
        _s.Settings.Ai.KeyProtected = enc;
        _s.Save();
        _key.Clear();
        UpdateKeyState();
        UI.Info(Loc.T("ai_key_saved"));
    }

    private void RemoveKey()
    {
        _s.Settings.Ai.KeyProtected = null;
        _s.Settings.Ai.Consent = false;
        _s.Save();
        _key.Clear();
        UpdateKeyState();
        UI.Info(Loc.T("ai_key_removed"));
    }

    // ---------------------------------------------------------------- chat
    private Border Bubble(bool user, string text)
    {
        var head = UI.T(Loc.T(user ? "ai_you" : "ai_name"), 11, user ? Theme.Gold : Theme.Yellow, bold: true);
        var body = UI.T(text, 13, Theme.Text, wrap: true);
        body.ContextMenu = new ContextMenu();
        var copy = new MenuItem { Header = Loc.T("ai_copy") };
        copy.Click += (_, _) => { try { Clipboard.SetText(text); } catch (Exception) { /* appunti occupati */ } };
        body.ContextMenu.Items.Add(copy);
        return new Border
        {
            Background = user ? Theme.WithAlpha(Theme.YellowC, 0.08) : Theme.Card,
            BorderBrush = user ? Theme.WithAlpha(Theme.YellowC, 0.35) : Theme.Line,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 12),
            Margin = new Thickness(user ? 70 : 0, 0, user ? 0 : 70, 10),
            Child = UI.V(head.M(0, 0, 0, 4), body),
        };
    }

    private void AddBubble(bool user, string text)
    {
        _transcript.Children.Add(Bubble(user, text));
        _scroll.ScrollToEnd();
    }

    private void NewChat()
    {
        _cts?.Cancel();
        _history.Clear();
        _transcript.Children.Clear();
        _thinking = null;
        SetBusy(false);
        AddBubble(false, Loc.T("ai_welcome"));
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _send.IsEnabled = !busy;
        _input.IsEnabled = !busy;
    }

    private string LocalSummary() => string.Join("\n\n", _list.Select(i => $"• {i.Title}: {i.Text}"));

    private async Task SendAsync(string raw, bool offlineSummary = false)
    {
        string text = raw.Trim();
        if (text.Length == 0 || _busy) return;
        var ai = _s.Settings.Ai;
        string? key = Dpapi.Unprotect(ai.KeyProtected);
        _input.Clear();

        if (string.IsNullOrEmpty(key))
        {
            AddBubble(true, text);
            // senza chiave "Analizza il mio sistema" funziona comunque, in locale
            AddBubble(false, offlineSummary && _list.Count > 0 ? LocalSummary() : Loc.T("ai_no_key"));
            return;
        }
        if (!ai.Consent)
        {
            string msg = string.Format(Loc.T("ai_consent"), ai.SendProcessNames ? Loc.T("ai_consent_procs") : "");
            if (UI.Ask(msg, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) { _input.Text = text; return; }
            ai.Consent = true;
            _s.Save();
        }
        var input = _s.BuildAdvisorInput();
        if (input is null) return;

        AddBubble(true, text);
        _history.Add(new ChatMessage("user", text));
        var msgs = _history.TakeLast(12).ToList();
        string snapshot = ClaudeClient.BuildSnapshot(input, Advisor.Analyze(input), ai.SendProcessNames, Sys.IsAdmin());
        msgs[^1] = msgs[^1] with { Content = snapshot + "\nUSER QUESTION:\n" + text };   // il riepilogo e' sempre aggiornato

        SetBusy(true);
        _thinking = Bubble(false, Loc.T("ai_thinking"));
        _transcript.Children.Add(_thinking);
        _scroll.ScrollToEnd();
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var reply = await ClaudeClient.AskAsync(key, ai.Model, ClaudeClient.SystemPrompt(Loc.Lang), msgs, cts.Token);
        if (cts.IsCancellationRequested) return;   // nuova chat nel frattempo

        if (_thinking is not null) _transcript.Children.Remove(_thinking);
        _thinking = null;
        if (reply.Ok)
        {
            _history.Add(new ChatMessage("assistant", reply.Text));
            AddBubble(false, reply.Text);
        }
        else
        {
            _history.RemoveAt(_history.Count - 1);   // la domanda non ha avuto risposta
            AddBubble(false, Loc.T(reply.ErrorKey) + (reply.Detail.Length > 0 && reply.ErrorKey is "ai_err_other" or "ai_err_net" ? " " + reply.Detail : ""));
        }
        SetBusy(false);
        _input.Focus();
    }

    // ---------------------------------------------------------------- aggiornamento
    public override void Refresh(MonitorState state)
    {
        if ((DateTime.UtcNow - _lastAnalysis).TotalSeconds >= 3 || _list.Count == 0)
        {
            var input = _s.BuildAdvisorInput();
            if (input is not null)
            {
                _lastAnalysis = DateTime.UtcNow;
                _list = Advisor.Analyze(input);
                int score = Advisor.Score(_list);
                _score.Value = score;
                _score.Override = null;
                string sig = AiUi.Signature(_list);
                if (sig != _sig)
                {
                    _sig = sig;
                    _insights.Children.Clear();
                    foreach (var i in _list) _insights.Children.Add(AiUi.Row(i, _s.Navigate));
                }
            }
        }

        var ev = _s.Alerts.Entries.Take(10).ToList();
        string evSig = ev.Count + (ev.Count > 0 ? ev[0].Time.Ticks.ToString() : "");
        if (evSig != _evSig)
        {
            _evSig = evSig;
            _events.Children.Clear();
            if (ev.Count == 0) _events.Children.Add(UI.Dim(Loc.T("ai_events_none"), 12.5));
            foreach (var e in ev)
            {
                var g = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.Children.Add(UI.T(e.Time.ToString("HH:mm:ss"), 12, Theme.Mute, mono: true));
                var t = UI.T(Loc.T(e.Key), 12.5, e.Key == "alert_crit" ? Theme.Red : Theme.Orange, bold: true, wrap: true);
                Grid.SetColumn(t, 1);
                g.Children.Add(t);
                _events.Children.Add(g);
            }
        }
    }
}
