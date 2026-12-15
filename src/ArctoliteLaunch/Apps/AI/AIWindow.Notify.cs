using System.Windows;
using System.Windows.Controls;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Arctolite.UI.Apps.AI.Suite;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.AI;

// "Tell me when an answer is ready": a Windows notification (clicking it opens that chat) and/or a sound when an
// answer finishes, for big models that take a while. The decision is AnswerNotice.Decide (Core, unit-tested).
//
// Hooks: NotifyAnswerReady(turn, seconds)  RunAsync, when the answer is complete (AIDone)
//        BuildNotifySettings(section)      the Answers settings section
internal sealed partial class AIWindow
{
    void NotifyAnswerReady(ChatTurn turn, double seconds)
    {
        try
        {
            bool inFront = IsActive && WindowState != WindowState.Minimized;
            var action = AnswerNotice.Decide(AnswerNotice.Parse(Prefs.NotifyWhenDone), seconds, inFront, Prefs.NotifySound,
                voiceChat: _voiceState != VoiceChatState.Off);
            if (!action.Any) return;
            if (!action.Toast)
            {
                System.Media.SystemSounds.Asterisk.Play();
                return;
            }
            // A private chat isn't saved (nothing to open) and, like a locked window, never shows what was asked.
            bool hidden = _incognito || Prefs.LockEnabled;
            var (title, body) = AnswerNotice.Text(turn.Question, turn.Text.ToString(), seconds, hidden);
            string launch = _conversationId != 0 && !_incognito ? AIArgument.ConversationLink(_conversationId) : AIArgument.Scheme;
            var xml = "<toast activationType=\"protocol\" launch=\"" + AppNotifier.X(launch) + "\"><visual><binding template=\"ToastGeneric\">"
                + "<text>" + AppNotifier.X(title) + "</text><text>" + AppNotifier.X(body) + "</text></binding></visual>"
                + (action.Sound ? "" : "<audio silent=\"true\"/>") + "</toast>";
            AppNotifier.Show(AIApp.Info, "answers", "answer", xml); // one at a time: a newer answer replaces it
        }
        catch (Exception ex) { Log.Warn("AI answer notice: " + ex.Message); }
    }

    /// <summary>Hook: the "Tell me when an answer is ready" lines of the Answers section.</summary>
    void BuildNotifySettings(StackPanel section)
    {
        var modes = new[] { AnswerNoticeMode.Auto, AnswerNoticeMode.Always, AnswerNoticeMode.Off };
        int at = Math.Max(0, Array.IndexOf(modes, AnswerNotice.Parse(Prefs.NotifyWhenDone)));
        SettingsLine(section, "Tell me when an answer is ready",
            $"Automatic: a notification when Arctolite AI is in the background, and a sound when an answer took over {AnswerNotice.LongSeconds:0} seconds. Click the notification to open the chat.",
            SettingsChips(new[] { "Automatic", "Every answer", "Off" }, at, i => { Prefs.NotifyWhenDone = modes[i].ToString(); AIApp.SavePrefs(); }), below: true);
        SettingsLine(section, "Play a sound", "With the notification (Windows' Focus and Do not disturb still apply).",
            SettingsToggle(Prefs.NotifySound, v => { Prefs.NotifySound = v; AIApp.SavePrefs(); }));
    }
}
