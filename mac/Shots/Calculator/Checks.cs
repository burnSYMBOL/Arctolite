using Arctolite.Checks;
using Arctolite.Core.Apps.Calculator;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Calculator;
using Avalonia.Input.Platform;

int asked = 0;
CalculatorWindow.FetchRates = () => { asked++; return Task.FromResult("""{"result":"success","time_last_update_unix":1798700000,"rates":{"USD":1,"EUR":0.9,"GBP":0.8,"JPY":150,"CHF":0.88,"CAD":1.4,"AUD":1.5,"INR":85,"CNY":7.1,"MXN":18,"BRL":5.5,"KRW":1400,"SEK":10,"XOF":600}}"""); };
if (args.Length < 2) return Drive.Parts(args, "calculator", "keys", "notepad", "more", "graph", "anywhere");
if (args[1] != "keys") return CalculatorParts.Run(args, () => asked);
return Drive.Run("calculator", args, Arctolite.Program.Window, async d =>
{
    CalculatorWindow w() => (CalculatorWindow)d.W; string Shown() => Avalonia.Automation.AutomationProperties.GetName(d.All<TextBlock>().OrderByDescending(t => t.FontSize).First()) ?? "";
    async Task Sum(string keys, string want) { await d.Key(Key.Escape); await d.Type(keys); await d.Key(Key.Enter); d.Is(d.Sees(want) && Shown() == want, $"{keys} = {want}", Shown()); }
    await d.Pic("1-basic");
    await d.Click("7"); await d.Click("Multiply"); await d.Click("6"); await d.Click("Equals"); d.Is(Shown() == "42", "clicked keys work", Shown());
    await Sum("0.1+0.2", "0.3"); await Sum("2+3*4", "14"); await Sum("200+10%", "220"); await Sum("12*(3+4)", "84"); await Sum("2^10", "1,024"); await Sum("5!", "120"); await Sum("1/0", "Can't divide by zero");
    await d.Key(Key.Escape); await d.Type("123"); await d.Key(Key.Back); d.Is(Shown() == "12", "Delete takes the last digit off", Shown()); await d.Key(Key.F9); d.Is(Shown().EndsWith("12") && Shown().Length == 3, "F9 changes the sign", Shown());
    await d.Key(Key.C, RawInputModifiers.Meta); var clip = await w().Clipboard!.TryGetTextAsync(); d.Is(clip == "-12", "⌘C copies the number", clip); d.Is(Shown().Length == 3, "and types nothing");
    async Task Paste(string text, string want) { await w().Clipboard!.SetTextAsync(text); await d.Key(Key.Escape); await d.Key(Key.V, RawInputModifiers.Meta); await d.Pump(100); d.Is(Shown() == want, $"⌘V of \"{text}\"", Shown()); }
    await Paste("1,234.5", "1,234.5"); await Paste("$20", "20"); await Paste("sin(30) + √16", "4.5"); await Paste("hello", "0"); d.Is(d.Toast!.Contains("isn't a number"), "says what couldn't be pasted", d.Toast);
    await d.Key(Key.Escape); await d.Type("987654"); var disp = d.Named("Display")!; var at = disp.TranslatePoint(new Point(disp.Bounds.Width / 2, disp.Bounds.Height - 30), d.W)!.Value; await d.Drag(at, at + new Vector(-90, 0)); d.Is(Shown() == "98,765", "a sideways drag deletes a digit", Shown()); await d.ClickAt(at, MouseButton.Right); d.Is(d.Sees("Paste"), "right-click has Copy and Paste"); await d.Key(Key.Escape);

    // The scientific keypad on a wide window, and the tape.
    d.W.Width = 1180; await d.Pump(300); d.Is(d.Named("Sine") is not null, "a wide window gets the scientific keys"); await d.Key(Key.Escape); await d.Type("30"); await d.Click("Sine"); d.Is(Shown() == "0.5", "sin 30° = 0.5", Shown());
    await d.Click("Second functions"); d.Is(d.Named("Arc sine") is not null, "2nd shows the inverse functions"); await d.Click("Second functions"); await d.Click("Memory add"); await d.Key(Key.Y, RawInputModifiers.Meta); d.Is(d.Sees("12 × ( 3 + 4 )") && d.Sees("Today"), "⌘Y opens the tape"); await d.Pic("2-scientific-history");
    await d.Key(Key.F, RawInputModifiers.Meta); await d.Type("1,024"); d.Is(d.Sees("1 calculation"), "the tape can be searched", d.Texts[^60..]); await d.Key(Key.Escape); await d.Key(Key.Escape);
    await d.Click(d.All<TextBlock>(t => t.Text == "= 84").First()); d.Is(Shown() == "84", "a click uses an answer again", Shown()); await d.Click(d.All<TextBlock>(t => t.Text == "12 × ( 3 + 4 )").Last()); await d.Type("+1"); await d.Key(Key.Enter); d.Is(Shown() == "85", "and the whole calculation", Shown());
    await d.Click(d.All<TextBlock>(t => t.Text == "= 120").First(), MouseButton.Right); await d.Pic("3-history-menu"); await d.Click("Delete"); d.Is(!d.Sees("= 120"), "deleted"); await d.Click("Undo"); d.Is(d.Sees("= 120"), "and back with Undo");

    // Everything survives a restart.
    await d.Pump(200); await d.Reopen(); d.Is(d.Sees("= 120") && d.Sees("M"), "the tape and the memory survive a restart");

    // The converter.
    await d.Key(Key.D3, RawInputModifiers.Meta); d.Is(d.Sees("Convert") && d.Sees("Temperature"), "the converter"); await d.Type("1"); await d.Click("Temperature"); await d.Pic("4-converter"); await d.Key(Key.Escape); await d.Type("100"); d.Is(d.Sees("212") || d.Sees("37.7777"), "100° converts", d.Texts); await d.Click("Swap units"); d.Is(d.Sees("212") && d.Sees("100") || d.Sees("37.7777"), "swapped");
    await d.Click("Currency"); d.Is(asked == 0 && d.Sees("Click here to get exchange rates"), "nothing is fetched before it's asked for"); await d.Pic("5-currency-ask"); await d.Click(d.All<TextBlock>(t => t.Text!.StartsWith("Click here to get")).First()); await d.Pump(200); d.Is(asked == 1 && d.Sees("90") && d.Sees("open.er-api.com"), "a click fetches the rates", asked + ""); await d.Pic("6-currency");
    await d.Click("Convert to"); await d.Type("pound"); await d.Pic("7-pick"); await d.Key(Key.Enter); d.Is(d.Sees("GBP") && d.Sees("80"), "another currency"); await d.Reopen(); d.Is(asked == 1 && d.Sees("80") | d.Sees("0"), "the saved rates are used, not fetched again", asked + "");
    await d.Click("Calculator"); d.Is(d.Named("Sine") is not null, "and back to the calculator");

    // Looks, settings, a small window.
    await d.Click("More"); await d.Pic("8-menu"); await d.Click("Settings…"); await d.Click("Light"); await d.Pic("9-settings"); await d.Click("Accent"); await d.Click("Done"); await d.Pic("10-light-accent"); await d.Key(Key.D1, RawInputModifiers.Meta); await d.Key(Key.Y, RawInputModifiers.Meta); d.W.Width = 700; d.W.Height = 520; await d.Pic("11-small-light"); await d.Key(Key.D2, RawInputModifiers.Meta); await d.Pic("12-small-scientific"); var tiny = d.All<CalcKey>(k => k.Bounds.Width < 36 || k.Bounds.Height < 36).Select(k => $"{k.Bounds.Width:0}×{k.Bounds.Height:0}").FirstOrDefault(); d.Is(tiny is null && d.Small() == "", "a finger can hit every key even in a small window", tiny + " " + d.Small()); await d.Key(Key.D3, RawInputModifiers.Meta); await d.Pic("13-small-converter"); d.W.Width = 420; d.W.Height = 640; await d.Pic("14-narrow-converter"); d.Is(d.Small() == "", "and in the converter", d.Small());
    await d.Key(Key.D1, RawInputModifiers.Meta); await d.Key(Key.Y, RawInputModifiers.Meta); await d.Pic("15-narrow-history"); await d.Key(Key.Y, RawInputModifiers.Meta);
    await d.Click("More"); await d.Click("Dark"); await d.Pic("16-dark-small"); d.W.Width = 1100; d.W.Height = 720; await d.Key(Key.D2, RawInputModifiers.Meta); await d.Click("More"); await d.Click("Button colour: Orange (default)"); await d.Type("5+"); await d.Pic("17-dark-scientific"); await d.Key(Key.D3, RawInputModifiers.Meta); await d.Pic("18-dark-converter");
}, null, 460, 780);
