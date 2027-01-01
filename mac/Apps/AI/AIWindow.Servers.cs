using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>Tool servers in the window: the settings page, the question before a tool is used, and the chip that leaves them out.</summary>
internal sealed partial class AIWindow
{
    /// <summary>Left out for the next questions of this chat.</summary>
    bool _noServers;

    IOutsideTools? OutsideForQuestion() => _noServers || !ToolServers.Usable ? null : new OutsideTools(AskForTool, m => Dispatcher.UIThread.Post(() => Toast(m, "Tool servers…", () => _ = ShowSettings("servers"))));

    void AddServersChip()
    {
        if (!ToolServers.Usable) return; int n = ToolServers.Now.Servers.Count(s => s.On); var c = ChatUi.Chip(P, "sf:server.rack", n == 1 ? ToolServers.Now.Servers.First(s => s.On).Name : n + " servers", !_noServers, "Tool servers"); c.ToolTip = _noServers ? "Tool servers are left out" : "May use tools of your servers; each use asks first"; AutomationProperties.SetItemStatus(c, _noServers ? "Off" : "On"); c.Click += () => { _noServers = !_noServers; RenderChips(); }; _optionsRow.Children.Add(c);
    }

    /// <summary>Asks on the window. Nobody there to answer (locked, closed to the menu bar), or the answer stopped: no.</summary>
    Task<ToolAnswer> AskForTool(ToolServer s, OutsideTool t, string args, CancellationToken ct)
    {
        var said = new TaskCompletionSource<ToolAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.UIThread.Post(async () =>
        {
            if (_locked || !IsVisible || ct.IsCancellationRequested) { said.TrySetResult(ToolAnswer.No); return; } Action? shut = null; using var gone = ct.Register(() => Dispatcher.UIThread.Post(() => shut?.Invoke()));
            var a = await Sheets.Show<ToolAnswer?>(done =>
            {
                shut = () => done(ToolAnswer.No); var p = new StackPanel(); p.Children.Add(SheetHost.Header($"Use “{t.Name}”?", $"The model wants to use this tool of {s.Name}{(s.Local ? ", a program on this Mac" : " (" + new Uri(s.Address).Host + ")")}."));
                var words = Ui.Text(OutsideTools.Readable(args), 14, Skin.Text, wrap: true); words.FontFamily = Skin.MonoFont; p.Children.Add(Ui.Text(s.Local ? "It would be given" : "It would be sent", 13, Skin.SubText, FontWeights.SemiBold)); p.Children.Add(new Border { Child = new ScrollViewer { Content = words, MaxHeight = 200, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, Background = Skin.GlassFill, BorderBrush = Skin.GlassStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10), Margin = new Thickness(0, 6, 0, 12) });
                if (t.Description.Length > 0) { p.Children.Add(Ui.Text("What it says it does", 13, Skin.SubText, FontWeights.SemiBold)); var d = Ui.Text(t.Description.Length > 400 ? t.Description[..400] + "…" : t.Description, 13.5, Skin.Text, wrap: true); d.Margin = new Thickness(0, 4, 0, 0); p.Children.Add(d); }
                if (!t.ReadsOnly) p.Children.Add(SettingsNote("It doesn't say that it only reads: it may change or send something.", warn: true));
                var no = new GlassButton(null, "Don't allow"); var always = new GlassButton(null, "Always allow this tool"); var once = new GlassButton(null, "Allow once", accent: true); no.Click += () => done(ToolAnswer.No); always.Click += () => done(ToolAnswer.Always); once.Click += () => done(ToolAnswer.Once); p.Children.Add(SheetHost.Buttons(no, always, once)); return p;
            }, 560);
            said.TrySetResult(a ?? ToolAnswer.No); FocusComposer();
        });
        return said.Task;
    }

    void BuildServersSection(StackPanel body, SettingsSession ss)
    {
        var l = ToolServers.Now; var host = new StackPanel(); body.Children.Add(host);
        void Render()
        {
            host.Children.Clear(); var top = SettingsSection(host, "Tool servers (MCP)", "Programs and web services that give the model more tools: your calendar, notes, a database. Only add ones you trust. Each use asks first, with what would be handed over, unless you allow a tool for good. The quick-ask bar and voice chat don't use them.");
            SettingsLine(top, "Use tool servers", l.On ? "Asked when a question seems to need them. They end after ten quiet minutes and with the window." : "Off: none is started or contacted.", SettingsToggle(l.On, v => { l.On = v; ToolServers.Save(); if (!v) _ = Task.Run(ToolServers.CloseAll); RenderChips(); Render(); }));
            foreach (var s in l.Servers.ToList()) host.Children.Add(ServerCard(s, Render));
            var add = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) }; var web = new GlassButton(Glyph.Globe, "Add a web address…") { Margin = new Thickness(0, 0, 8, 8), MinHeight = 38 }; var own = new GlassButton("sf:terminal", "Add a program on this Mac…") { MinHeight = 38 }; web.Click += async () => { if (await EditServer(null, false)) Render(); }; own.Click += async () => { if (await EditServer(null, true)) Render(); }; add.Children.Add(web); add.Children.Add(own); host.Children.Add(add);
            host.Children.Add(SettingsNote("Arctolite AI installs nothing for a server. A program's own instructions say what it needs and which command starts it."));
        }
        Render();
    }

    Control ServerCard(ToolServer s, Action redraw)
    {
        var card = new StackPanel(); var head = new DockPanel { MinHeight = 38 }; var sw = SettingsToggle(s.On, v => { s.On = v; ToolServers.Save(); RenderChips(); }); AutomationProperties.SetName(sw, "Use " + s.Name); sw.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(sw, Dock.Right); head.Children.Add(sw); var i = Ui.Icon(s.Local ? "sf:terminal" : Glyph.Globe, 16, Skin.AccentText); i.Width = 28; i.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(i, Dock.Left); head.Children.Add(i);
        var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; t.Children.Add(Ui.Text(s.Name, 15.5, Skin.Text, FontWeights.SemiBold)); var where = Ui.Text(s.Local ? s.Command : s.Address, 12.5, Skin.SubText); where.TextTrimming = TextTrimming.CharacterEllipsis; t.Children.Add(where); head.Children.Add(t); card.Children.Add(head);
        var note = SettingsNote(ToolServers.Trouble.GetValueOrDefault(s.Id) ?? "", warn: true); note.IsVisible = note.Text!.Length > 0; card.Children.Add(note); var tools = new StackPanel { Margin = new Thickness(0, 6, 0, 0) }; card.Children.Add(tools);
        var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) }; GlassButton B(string? g, string text, string name, bool danger = false) { var b = new GlassButton(g, text, danger: danger) { MinHeight = 36, Margin = new Thickness(0, 0, 8, 0) }; AutomationProperties.SetName(b, name + " " + s.Name); row.Children.Add(b); return b; }
        var look = B("sf:checklist", "Test and show tools", "Test"); var edit = B(Glyph.Edit, "Change…", "Change"); var del = B(Glyph.Delete, "Remove…", "Remove", true); card.Children.Add(row);
        look.Click += async () =>
        {
            look.IsEnabled = false; note.IsVisible = false; tools.Children.Clear(); tools.Children.Add(Ui.Text(s.Local ? "Starting it…" : "Asking it…", 13, Skin.SubText));
            try
            {
                var l = await Task.Run(() => ToolServers.ToolsAsync(s, CancellationToken.None)); tools.Children.Clear(); tools.Children.Add(Ui.Text(l.Count == 0 ? "It works, but offers no tools." : l.Count == 1 ? "It works: 1 tool" : $"It works: {l.Count} tools", 13, Skin.SubText, FontWeights.SemiBold));
                foreach (var x in l)
                {
                    var tool = x; var r = new DockPanel { Margin = new Thickness(0, 6, 0, 0), MinHeight = 38 }; int now = s.Off.Contains(x.Name) ? 2 : ToolServers.IsAllowed(s, x) ? 1 : 0; string[] says = ["Asks", "Allowed", "Off"]; var b = new GlassButton(null, says[now] + "…") { MinHeight = 36, MinWidth = 96, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(b, $"{x.Name}: {says[now]}"); DockPanel.SetDock(b, Dock.Right); r.Children.Add(b);
                    void Set(int k) { s.Off.Remove(tool.Name); s.Allowed.Remove(tool.Name); if (k == 1) s.Allowed[tool.Name] = ToolServers.Print(tool); if (k == 2) s.Off.Add(tool.Name); ToolServers.Save(); b.Text = says[k] + "…"; AutomationProperties.SetName(b, $"{tool.Name}: {says[k]}"); }
                    b.Click += async () => { int k = await Sheets.Pick(tool.Name, [("sf:hand.raised", "Ask each time"), (Glyph.Check, "Always allow"), (Glyph.Close, "Never use it")], tool.ReadsOnly ? "It says it only reads." : "It may change or send things."); if (k >= 0) Set(k); };
                    var w = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; w.Children.Add(Ui.Text(x.Name, 14, Skin.Text, FontWeights.SemiBold)); if (x.Description.Length > 0) { var d = Ui.Text(x.Description.ReplaceLineEndings(" "), 12.5, Skin.SubText, wrap: true); d.MaxHeight = Skin.Fs(12.5) * 2.8; w.Children.Add(d); } r.Children.Add(w); tools.Children.Add(r);
                }
            }
            catch (Exception ex) { tools.Children.Clear(); note.Text = ex is McpException ? ex.Message : "That didn't work: " + ex.Message; note.IsVisible = true; if (ex is not McpException) Log.Warn("Tool server: " + ex.GetType().Name); }
            look.IsEnabled = true;
        };
        edit.Click += async () => { if (await EditServer(s, s.Local)) redraw(); };
        del.Click += async () => { if (!await Sheets.Confirm($"Remove {s.Name}?", "It isn't used any more, and its token is deleted from the Keychain." + (s.Local ? " The program itself stays on this Mac." : ""), "Remove", danger: true)) return; ToolServers.Remove(s); RenderChips(); redraw(); };
        return new Border { Child = card, Background = Skin.GlassFill, BorderBrush = Skin.GlassStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 12), Margin = new Thickness(0, 12, 0, 0) };
    }

    async Task<bool> EditServer(ToolServer? old, bool local) => await Sheets.Show<bool?>(done =>
    {
        var s = new StackPanel(); s.Children.Add(SheetHost.Header(old is null ? local ? "Add a program" : "Add a web address" : "Change " + old.Name, local ? "Exactly this command is started, with your rights: it can do whatever you can. Only use programs you know." : "Whoever runs the server sees what a tool is given. Questions themselves aren't sent."));
        var name = new GlassTextBox("Name, like “Calendar”", old?.Name ?? "", 15); AutomationProperties.SetName(name.Box, "Server name"); s.Children.Add(name); var at = new GlassTextBox(local ? "Command, like /opt/homebrew/bin/notes-server --read-only" : "Address, like https://tools.example.com/mcp", (local ? old?.Command : old?.Address) ?? "", 15) { Margin = new Thickness(0, 10, 0, 0) }; AutomationProperties.SetName(at.Box, local ? "Command" : "Server address"); if (local) at.Box.FontFamily = Skin.MonoFont; s.Children.Add(at);
        var shown = SettingsNote(""); if (local) s.Children.Add(shown); GlassTextBox? token = null; if (!local) { token = new GlassTextBox(old?.Token == true ? "Token: kept in the Keychain (type to replace it)" : "Token, if it needs one (kept in the Keychain)", "", 15) { Margin = new Thickness(0, 10, 0, 0) }; token.Box.PasswordChar = '•'; AutomationProperties.SetName(token.Box, "Token"); s.Children.Add(token); }
        void Shown() { var w = McpClient.Words(at.Text); shown.Text = w.Count == 0 ? "No shell is involved: ; | $ and * mean nothing special." : (McpClient.Find(w[0]) is { } f ? "Starts " + f : "There's no program “" + w[0] + "” on this Mac.") + (w.Count > 1 ? " with: " + string.Join("  ", w.Skip(1).Select(x => "“" + x + "”")) : ""); }
        at.Box.TextChanged += (_, _) => { if (local) Shown(); }; if (local) Shown(); var why = SettingsNote("", warn: true); why.IsVisible = false; s.Children.Add(why); foreach (var b in new[] { name.Box, at.Box }) b.TextChanged += (_, _) => why.IsVisible = false; if (!local) s.Children.Add(SettingsNote("Servers where you'd sign in on a web page (OAuth) aren't supported; one with a token is."));
        var no = new GlassButton(null, "Cancel"); no.Click += () => done(false); var ok = new GlassButton(null, old is null ? "Add" : "Save", accent: true); s.Children.Add(SheetHost.Buttons(no, ok));
        ok.Click += () =>
        {
            void Say(string t) { why.Text = t; why.IsVisible = true; } var n = name.Text.Trim(); var a = at.Text.Trim(); if (n.Length == 0) { Say("Give it a name."); return; } if (n.Length > 40) { Say("Use a shorter name."); return; } if (ToolServers.Now.Servers.Any(x => x != old && string.Equals(x.Name, n, StringComparison.CurrentCultureIgnoreCase))) { Say("There's already a server with that name."); return; }
            var words = McpClient.Words(a); if ((local ? words.Count == 0 ? "Enter the command." : McpClient.Find(words[0]) is null ? $"There's no program “{words[0]}” on this Mac." : null : McpClient.AddressProblem(a)) is { } bad) { Say(bad); return; }
            var x = old ?? new ToolServer(); bool moved = old is not null && (local ? old.Command : old.Address) != a; x.Name = n; if (local) x.Command = a; else x.Address = a; if (moved) { x.Allowed.Clear(); if (token is { Text.Length: 0 }) ToolServers.SetToken(x, ""); } // another server: nothing is allowed there yet, and it never gets the old one's token
            if (token is { Text.Length: > 0 } && !ToolServers.SetToken(x, token.Text)) { Say("The Keychain didn't take the token."); return; } if (old is null) ToolServers.Now.Servers.Add(x); else _ = Task.Run(ToolServers.CloseAll); ToolServers.Trouble.TryRemove(x.Id, out _); ToolServers.Save(); RenderChips(); done(true);
        };
        s.Loaded += (_, _) => name.Box.Focus(); return s;
    }, 560) == true;
}
