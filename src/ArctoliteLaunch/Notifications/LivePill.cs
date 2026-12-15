using System.Windows;
using System.Windows.Controls;

namespace Arctolite.UI.Notifications;

/// <summary>
/// 3.12: Live Activities no longer show on Home (nor as a pill at the top of the screen) — a timer shouldn't sit on
/// screen all the time. They live only at the top of the notification column beside Arctolite Center
/// (<see cref="NotificationColumn"/>). This stays as an always-collapsed placeholder because the launcher still adds it
/// under the top bar; it takes no space, subscribes to nothing and never renders.
/// </summary>
internal sealed class HomeLiveStrip : Border
{
    public HomeLiveStrip()
    {
        Visibility = Visibility.Collapsed;
        IsHitTestVisible = false;
    }
}
