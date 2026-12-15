using System.Security.Cryptography;
using System.Text;

namespace Arctolite.Core.Apps.AI;

/// <summary>
/// 3.19 prompt cache. Every answer starts with the same fixed system prompt (<see cref="PromptBuilder.FixedSystemPrompt"/>;
/// the date comes after it). llama-server keeps the processed prompt of its one slot and reuses the longest common
/// prefix of the next request (cache_prompt), but anything else that ran on the slot in between (follow-up questions,
/// a summary, a restart after the idle unload) throws it away, and Gemma 3's sliding-window cache keeps only the last
/// ~512 positions of a long prompt. So the processed fixed prompt is also saved to a slot file once
/// (--slot-save-path, POST /slots/0?action=save) and put back in milliseconds (action=restore) whenever the slot
/// holds something else. Files are keyed by everything that shapes the saved state.
/// </summary>
public static class PromptPrefix
{
    /// <summary>Slot files kept (oldest go first).</summary>
    public const int KeepFiles = 8;

    /// <summary>The folder for slot files, or null when llama-server couldn't be given it (non-ASCII path: it reads argv as ANSI).</summary>
    public static string? FolderFor(string dataDir)
    {
        var dir = Path.Combine(dataDir, "prompt-cache");
        if (!dir.All(c => c < 128)) return null;
        return dir;
    }

    /// <summary>A name llama-server accepts (letters, digits, '-', '.') and that can't leave the folder.</summary>
    public static bool ValidFileName(string name) =>
        name.Length is > 0 and <= 100 && name[0] != '.' && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.');

    /// <summary>
    /// The fixed part of a request's system prompt (null when the request doesn't start with a system prompt built as
    /// <see cref="PromptBuilder.SystemPrompt"/> at <paramref name="now"/>).
    /// </summary>
    public static string? FixedPart(IReadOnlyList<ChatMessage> messages, DateTimeOffset now)
    {
        if (messages.Count < 2 || messages[0].Role != "system" || messages[0].Images is { Count: > 0 }) return null;
        var content = messages[0].Content;
        var date = PromptBuilder.DatePart(now);
        if (!content.EndsWith(date, StringComparison.Ordinal) || content.Length == date.Length) return null;
        return content[..^date.Length];
    }

    /// <summary>
    /// The warm-up request for a fixed system prompt: the system prompt and an empty question (chat templates fold the
    /// system prompt into the first user turn, so a user turn is needed for it to be in the prompt at all). Its tokens
    /// match a real question's up to the end of the fixed part.
    /// </summary>
    public static IReadOnlyList<ChatMessage> WarmMessages(string fixedSystem) => new[] { new ChatMessage("system", fixedSystem), new ChatMessage("user", "") };

    /// <summary>
    /// The slot file for <paramref name="fixedSystem"/> run with <paramref name="o"/>: changes with the llama.cpp
    /// build, the model file (path and size), context size, cache types, processor/graphics chip and the text.
    /// </summary>
    public static string FileName(LlamaOptions o, long modelBytes, string fixedSystem)
    {
        var key = string.Join("\n", AIDownloads.LlamaBuild, o.ModelPath, modelBytes, o.ContextSize, o.UseGpu, o.CompactCache, o.CompactV, fixedSystem);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return "prefix-" + hash[..32] + ".bin";
    }

    /// <summary>Whether slot files can be used with these options (not with a vision part or a draft model: their state isn't saved the same way).</summary>
    public static bool Supported(LlamaOptions o) => o.Projector is null && o.DraftModel is null;

    /// <summary>Deletes the oldest slot files beyond <paramref name="keep"/> (never throws).</summary>
    public static void Prune(string folder, int keep = KeepFiles)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var f in new DirectoryInfo(folder).GetFiles("prefix-*.bin").OrderByDescending(f => f.LastWriteTimeUtc).Skip(keep))
                try { f.Delete(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
