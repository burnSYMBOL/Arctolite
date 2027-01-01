using Arctolite.Core.Apps.Input;
using Xunit;

namespace Arctolite.Tests;

public class KeyboardAutoShowTests
{
    static readonly Box Field = new(100, 100, 300, 40);
    static KeyboardAutoShow New() => new() { TouchWindowMs = 500, ShowDelayMs = 100, HideDelayMs = 400 };

    [Fact]
    public void Touch_into_field_opens_after_settle()
    {
        var k = New();
        k.Input(InputSource.Touch, 1000);
        k.Focus("a", Field, true, false, 1050);
        Assert.Equal(KeyboardCommand.None, k.Tick(1100));
        Assert.Equal(KeyboardCommand.Show, k.Tick(1150));
        Assert.Equal(KeyboardOwner.Auto, k.Owner);
    }

    [Fact]
    public void Pen_counts_like_touch()
    {
        var k = New();
        k.Input(InputSource.Pen, 0);
        k.Focus("a", Field, true, false, 10);
        Assert.Equal(KeyboardCommand.Show, k.Tick(200));
    }

    [Fact]
    public void Programmatic_focus_never_opens()
    {
        var k = New();
        k.Focus("a", Field, true, false, 5000); // no input at all
        Assert.Equal(KeyboardCommand.None, k.Tick(6000));
        // A touch long before the focus doesn't count either.
        k.Focus(null, default, false, false, 6100);
        k.Input(InputSource.Touch, 7000);
        k.Focus("b", Field, true, false, 7600);
        Assert.Equal(KeyboardCommand.None, k.Tick(8000));
    }

    [Fact]
    public void Mouse_click_and_keyboard_tab_never_open()
    {
        var k = New();
        k.Input(InputSource.Mouse, 0);
        k.Focus("a", Field, true, false, 10);
        Assert.Equal(KeyboardCommand.None, k.Tick(500));
        k.Input(InputSource.Touch, 600);
        k.HardwareKey(650); // Tab after touching somewhere
        k.Focus("b", Field, true, false, 660);
        Assert.Equal(KeyboardCommand.None, k.Tick(900));
        // Touch, then a mouse click: the mouse is the latest input.
        k.Input(InputSource.Touch, 1000);
        k.Input(InputSource.Mouse, 1100);
        k.Focus("c", Field, true, false, 1110);
        Assert.Equal(KeyboardCommand.None, k.Tick(1500));
    }

    [Fact]
    public void Own_window_tap_must_land_on_the_field()
    {
        var k = New();
        // Tapping a tile that opens Settings, whose search box then takes focus by itself.
        k.OwnPress(InputSource.Touch, 600, 700, 0);
        k.Focus("search", Field, true, true, 120);
        Assert.Equal(KeyboardCommand.None, k.Tick(400));
        // Tapping the search box itself (already focused): opens.
        k.OwnPress(InputSource.Touch, 150, 120, 1000);
        k.TapEnded(150, 120, 1000, 1080);
        Assert.Equal(KeyboardCommand.Show, k.Tick(1080));
    }

    [Fact]
    public void Own_window_tap_into_unfocused_field_opens()
    {
        var k = New();
        k.OwnPress(InputSource.Touch, 120, 110, 0);
        k.Focus("a", Field, true, true, 30);
        Assert.Equal(KeyboardCommand.Show, k.Tick(200));
    }

    [Fact]
    public void Tap_on_focused_field_needs_focus_before_tap_and_a_hit()
    {
        var k = New();
        k.Focus("a", Field, true, false, 0); // programmatic
        k.Input(InputSource.Touch, 2000);
        k.TapEnded(900, 900, 2000, 2100); // elsewhere
        Assert.Equal(KeyboardCommand.None, k.Tick(2200));
        k.Input(InputSource.Touch, 3000);
        k.TapEnded(110, 110, 3000, 3100);
        Assert.Equal(KeyboardCommand.Show, k.Tick(3100));
        // Field focused by a later event than the tap start: the tap check doesn't apply.
        var k2 = New();
        k2.Input(InputSource.Touch, 0);
        k2.Focus("x", Field, true, false, 9000);
        k2.TapEnded(110, 110, 100, 9001);
        Assert.Equal(KeyboardCommand.None, k2.Tick(9500));
    }

    [Fact]
    public void Leaving_fields_closes_auto_keyboard_debounced()
    {
        var k = New();
        k.Input(InputSource.Touch, 0);
        k.Focus("a", Field, true, false, 10);
        Assert.Equal(KeyboardCommand.Show, k.Tick(200));
        // Churn: away and straight back.
        k.Focus(null, default, false, false, 300);
        Assert.Equal(KeyboardCommand.None, k.Tick(500));
        k.Focus("a", Field, true, false, 550);
        Assert.Equal(KeyboardCommand.None, k.Tick(1500));
        // Moving to another field (Tab on our keyboard) keeps it, without any touch.
        k.Focus("b", Field, true, false, 1600);
        Assert.Equal(KeyboardCommand.None, k.Tick(2500));
        Assert.Equal(KeyboardOwner.Auto, k.Owner);
        // Leaves for good.
        k.Focus(null, default, false, false, 3000);
        Assert.Equal(KeyboardCommand.None, k.Tick(3300));
        Assert.Equal(KeyboardCommand.Hide, k.Tick(3400));
        Assert.Equal(KeyboardOwner.None, k.Owner);
    }

    [Fact]
    public void Manual_keyboard_is_never_closed()
    {
        var k = New();
        k.ShownByUser();
        k.Input(InputSource.Touch, 0);
        k.Focus("a", Field, true, false, 10);
        Assert.Equal(KeyboardCommand.None, k.Tick(200));
        k.Focus(null, default, false, false, 300);
        Assert.Equal(KeyboardCommand.None, k.Tick(5000));
        k.Focus("a", Field, true, false, 5100);
        Assert.Equal(KeyboardCommand.None, k.Submitted());
        Assert.Equal(KeyboardCommand.None, k.HardwareKey(5200));
        Assert.Equal(KeyboardOwner.Manual, k.Owner);
    }

    [Fact]
    public void Auto_keyboard_taken_over_by_user_stays()
    {
        var k = New();
        k.Input(InputSource.Touch, 0);
        k.Focus("a", Field, true, false, 10);
        Assert.Equal(KeyboardCommand.Show, k.Tick(200));
        k.ShownByUser();
        k.Focus(null, default, false, false, 300);
        Assert.Equal(KeyboardCommand.None, k.Tick(5000));
    }

    [Fact]
    public void Enter_closes_single_line_but_not_multiline()
    {
        var k = New();
        k.Input(InputSource.Touch, 0);
        k.Focus("search", Field, true, false, 10);
        k.Tick(200);
        Assert.Equal(KeyboardCommand.Hide, k.Submitted());
        Assert.Equal(KeyboardOwner.None, k.Owner);
        // Focus stays in the field: no reopening without a new tap.
        Assert.Equal(KeyboardCommand.None, k.Tick(2000));

        var m = New();
        m.Input(InputSource.Touch, 0);
        m.Focus("doc", new Box(0, 0, 800, 600), false, false, 10);
        m.Tick(200);
        Assert.Equal(KeyboardCommand.None, m.Submitted());
        Assert.Equal(KeyboardOwner.Auto, m.Owner);
    }

    [Fact]
    public void Hardware_typing_and_user_close()
    {
        var k = New();
        k.Input(InputSource.Touch, 0);
        k.Focus("a", Field, true, false, 10);
        k.Tick(200);
        Assert.Equal(KeyboardCommand.Hide, k.HardwareKey(300));
        // Pending shows are cancelled by a physical key.
        k.Focus(null, default, false, false, 400);
        k.Input(InputSource.Touch, 1000);
        k.Focus("b", Field, true, false, 1010);
        k.HardwareKey(1050);
        Assert.Equal(KeyboardCommand.None, k.Tick(1200));
        // User closes an auto keyboard: nothing closes or reopens it until a new tap.
        k.Input(InputSource.Touch, 2000);
        k.Focus("c", Field, true, false, 2010);
        Assert.Equal(KeyboardCommand.Show, k.Tick(2200));
        k.Hidden();
        Assert.Equal(KeyboardCommand.None, k.Tick(4000));
    }

    [Fact]
    public void Disabled_never_opens()
    {
        var k = New();
        k.Enabled = false;
        k.Input(InputSource.Touch, 0);
        k.Focus("a", Field, true, false, 10);
        Assert.Equal(KeyboardCommand.None, k.Tick(500));
    }

    [Fact]
    public void Single_line_shape()
    {
        Assert.True(FieldShape.IsSingleLine("Edit", 32, 1));
        Assert.True(FieldShape.IsSingleLine("ControlType.ComboBox", 80, 1.5));
        Assert.False(FieldShape.IsSingleLine("Edit", 200, 1));
        Assert.False(FieldShape.IsSingleLine("Document", 30, 1));
    }
}

public class KeyboardAutoShowOtherProcessTests
{
    [Fact]
    public void Other_arctolite_process_uses_pointer_position()
    {
        var k = new KeyboardAutoShow();
        var field = new Box(100, 100, 300, 40);
        k.Input(InputSource.Touch, 0);
        k.Focus("a", field, true, true, 50, (900, 900)); // tapped elsewhere (a tile), field focused itself
        Assert.Equal(KeyboardCommand.None, k.Tick(400));
        k.Focus(null, default, false, false, 500);
        k.Input(InputSource.Touch, 1000);
        k.Focus("a", field, true, true, 1050, (150, 120));
        Assert.Equal(KeyboardCommand.Show, k.Tick(1200));
    }
}
