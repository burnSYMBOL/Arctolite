namespace Arctolite.Core.Apps.Input;

public sealed record Emoji(string Char, string Category, string[] Words);

/// <summary>
/// The emoji page: the common emoji by category, each with search words, and a search that ranks whole-word matches
/// over prefix matches. (Windows' own emoji font draws them.)
/// </summary>
public static class EmojiCatalog
{
    public static readonly IReadOnlyList<(string Key, string Icon, string Name)> Categories = new[]
    {
        ("smileys", "😀", "Smileys"), ("people", "👋", "People"), ("animals", "🐶", "Animals & nature"), ("food", "🍎", "Food & drink"),
        ("activity", "⚽", "Activities"), ("travel", "🚗", "Travel & places"), ("objects", "💡", "Objects"), ("symbols", "❤️", "Symbols"),
    };

    // "emoji words…" per line, grouped by category.
    const string Data = """
        #smileys
        😀 grinning smile happy
        😃 smiley happy joy
        😄 smile happy laugh
        😁 grin beaming teeth
        😆 laughing satisfied
        😅 sweat smile relief
        🤣 rofl rolling laughing
        😂 joy tears laughing lol
        🙂 slight smile
        🙃 upside down silly
        😉 wink
        😊 blush smile happy
        😇 innocent halo angel
        🥰 love hearts adore
        😍 smiling heart eyes love crush
        🤩 star struck wow
        😘 kiss blow love
        😋 yum tasty delicious
        😛 tongue playful
        😜 wink tongue crazy
        🤪 zany crazy goofy
        🤗 hug hugging
        🤭 oops giggle hand mouth
        🤫 shush quiet secret
        🤔 thinking hmm
        😐 neutral meh
        😑 expressionless
        😶 no mouth speechless
        🙄 eye roll
        😏 smirk
        😬 grimace awkward
        😌 relieved calm
        😔 pensive sad
        😪 sleepy tired
        😴 sleeping zzz
        😷 mask sick
        🤒 thermometer sick ill
        🤯 mind blown exploding
        🥳 party celebrate birthday
        😎 cool sunglasses
        🤓 nerd geek glasses
        😕 confused
        😟 worried
        😮 surprised wow open mouth
        😳 flushed embarrassed
        🥺 pleading puppy eyes please
        😢 cry sad tear
        😭 sob crying loud
        😱 scream fear shocked
        😤 triumph huff
        😡 angry mad rage
        🤬 cursing swearing
        💀 skull dead
        💩 poop
        🤡 clown
        👻 ghost boo
        👽 alien
        🤖 robot bot
        #people
        👋 wave hello hi bye
        🤚 raised back hand
        ✋ hand high five stop
        👌 ok okay perfect
        🤌 pinched fingers italian
        ✌️ victory peace
        🤞 crossed fingers luck hope
        🤟 love you gesture
        🤘 rock horns metal
        🤙 call me shaka
        👈 point left
        👉 point right
        👆 point up
        👇 point down
        👍 thumbs up like yes good
        👎 thumbs down dislike no bad
        ✊ fist raised
        👊 punch fist bump
        👏 clap applause bravo
        🙌 raising hands hooray celebrate
        🤝 handshake deal agree
        🙏 pray please thanks folded hands
        💪 muscle strong flex
        👀 eyes look see
        🧠 brain smart
        👶 baby
        🧒 child kid
        👩 woman
        👨 man
        🧑‍💻 technologist coder developer laptop
        🏃 running run
        💃 dancer dance
        🙋 raising hand question
        🤷 shrug dunno whatever
        🤦 facepalm
        #animals
        🐶 dog puppy
        🐱 cat kitten
        🐭 mouse
        🐰 rabbit bunny
        🦊 fox
        🐻 bear
        🐼 panda
        🐨 koala
        🐯 tiger
        🦁 lion
        🐮 cow
        🐷 pig
        🐸 frog
        🐵 monkey
        🐔 chicken
        🐧 penguin
        🐦 bird
        🦄 unicorn
        🐝 bee
        🦋 butterfly
        🐢 turtle
        🐍 snake
        🐙 octopus
        🐬 dolphin
        🐳 whale
        🌸 blossom flower spring
        🌹 rose flower
        🌻 sunflower
        🌲 tree evergreen
        🍀 clover luck
        🔥 fire hot lit flame
        🌈 rainbow
        ☀️ sun sunny
        ⛅ cloud partly sunny
        🌧️ rain
        ❄️ snowflake snow cold
        ⚡ lightning zap electric
        🌙 moon night
        ⭐ star
        #food
        🍎 apple
        🍌 banana
        🍓 strawberry
        🍉 watermelon
        🍇 grapes
        🍋 lemon
        🥑 avocado
        🍅 tomato
        🥕 carrot
        🌽 corn
        🍞 bread
        🧀 cheese
        🍳 egg cooking
        🍔 burger hamburger
        🍟 fries
        🍕 pizza
        🌮 taco
        🍣 sushi
        🍜 noodles ramen
        🍦 ice cream
        🍩 donut doughnut
        🍪 cookie
        🎂 cake birthday
        🍫 chocolate
        🍿 popcorn movie
        ☕ coffee tea hot
        🍵 tea
        🍺 beer
        🍷 wine
        🥂 cheers toast champagne
        #activity
        ⚽ soccer football
        🏀 basketball
        🏈 american football
        ⚾ baseball
        🎾 tennis
        🏐 volleyball
        🎱 billiards pool
        🏓 ping pong table tennis
        🥊 boxing
        🎮 video game controller gaming
        🎲 dice game
        🧩 puzzle
        🎯 bullseye target dart
        🎨 art palette paint
        🎬 movie film clapper
        🎤 microphone karaoke sing
        🎧 headphones music
        🎸 guitar
        🎹 piano keyboard
        🏆 trophy win champion
        🥇 gold medal first
        🎉 party popper tada celebrate
        🎁 gift present
        🎈 balloon
        #travel
        🚗 car
        🚕 taxi
        🚌 bus
        🚲 bicycle bike
        🏍️ motorcycle
        🚂 train locomotive
        ✈️ airplane plane flight travel
        🚀 rocket launch
        🛸 ufo
        ⛵ sailboat boat
        🏠 house home
        🏢 office building
        🏥 hospital
        🏫 school
        🗽 statue liberty new york
        🗼 tower tokyo
        🏖️ beach vacation
        🏔️ mountain snow
        🌍 earth globe world
        🗺️ map
        ⛽ fuel gas
        🚦 traffic light
        #objects
        💡 idea light bulb
        📱 phone mobile
        💻 laptop computer
        ⌨️ keyboard
        🖥️ desktop computer monitor
        🖨️ printer
        🖱️ mouse computer
        📷 camera photo
        🎥 video camera
        📺 tv television
        🔋 battery
        🔌 plug
        🕹️ joystick
        ⏰ alarm clock
        ⌛ hourglass time
        📅 calendar date
        📌 pin pushpin
        📎 paperclip attachment
        ✏️ pencil write
        📝 memo note
        📚 books
        📖 book read
        📦 package box
        ✉️ envelope mail email
        📧 email
        🔑 key
        🔒 lock locked
        🔓 unlocked
        🔨 hammer tool
        🛠️ tools
        💰 money bag
        💵 dollar money cash
        💳 credit card
        🛒 cart shopping
        🎵 music note
        #symbols
        ❤️ heart love red
        🧡 orange heart
        💛 yellow heart
        💚 green heart
        💙 blue heart
        💜 purple heart
        🖤 black heart
        🤍 white heart
        💔 broken heart
        💕 two hearts love
        💯 hundred perfect score
        ✅ check done yes
        ✔️ check mark
        ❌ cross x no wrong
        ❗ exclamation important
        ❓ question
        ⚠️ warning caution
        🚫 prohibited no
        ♻️ recycle
        ➕ plus add
        ➖ minus
        ➗ divide
        ✖️ multiply times
        ➡️ right arrow
        ⬅️ left arrow
        ⬆️ up arrow
        ⬇️ down arrow
        🔁 repeat loop
        🆗 ok button
        🆕 new
        🔴 red circle
        🟢 green circle
        🔵 blue circle
        ✨ sparkles shiny magic
        💤 zzz sleep
        💬 speech bubble chat
        """;

    static List<Emoji>? _all;

    public static IReadOnlyList<Emoji> All => _all ??= Parse();

    static List<Emoji> Parse()
    {
        var list = new List<Emoji>();
        string cat = "smileys";
        foreach (var raw in Data.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line[0] == '#') { cat = line[1..]; continue; }
            int sp = line.IndexOf(' ');
            if (sp <= 0) { list.Add(new Emoji(line, cat, Array.Empty<string>())); continue; }
            list.Add(new Emoji(line[..sp], cat, line[(sp + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries)));
        }
        return list;
    }

    public static IEnumerable<Emoji> InCategory(string key) => All.Where(e => e.Category == key);

    /// <summary>
    /// Emoji whose words match every word of <paramref name="query"/> (each a whole word or the start of one); whole
    /// words rank first, then the catalogue order. Empty query → nothing.
    /// </summary>
    public static IReadOnlyList<Emoji> Search(string? query, int max = 40)
    {
        var terms = (query ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length == 0) return Array.Empty<Emoji>();
        var hits = new List<(Emoji e, int score, int order)>();
        for (int i = 0; i < All.Count; i++)
        {
            var e = All[i];
            int score = 0;
            bool all = true;
            foreach (var t in terms)
            {
                if (e.Words.Length > 0 && e.Words[0] == t) score += 3; // its name
                else if (e.Words.Any(w => w == t)) score += 2;
                else if (e.Words.Any(w => w.StartsWith(t, StringComparison.Ordinal))) score += 1;
                else { all = false; break; }
            }
            if (all) hits.Add((e, score, i));
        }
        return hits.OrderByDescending(h => h.score).ThenBy(h => h.order).Take(max).Select(h => h.e).ToList();
    }

    /// <summary>Puts <paramref name="emoji"/> first in the recent list (no duplicates, at most <paramref name="max"/>).</summary>
    public static List<string> AddRecent(IEnumerable<string>? recent, string emoji, int max = 24)
    {
        var list = (recent ?? Enumerable.Empty<string>()).Where(e => e != emoji).ToList();
        list.Insert(0, emoji);
        if (list.Count > max) list.RemoveRange(max, list.Count - max);
        return list;
    }
}
