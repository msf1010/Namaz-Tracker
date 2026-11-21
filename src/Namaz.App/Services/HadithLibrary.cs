using Namaz.Core.Domain;

namespace Namaz.App.Services;

/// <param name="Text">The Prophet's words, in the app's own short English rendering.</param>
/// <param name="Source">Collection and number, as cited on sunnah.com.</param>
/// <param name="Grade">Null for Sahih al-Bukhari and Sahih Muslim; otherwise the grading shown.</param>
public sealed record Hadith(string Text, string Source, string? Grade = null);

/// <summary>
/// Authentic ahadith shown in reminders, grouped by the prayer they are about. Every entry was
/// checked against the English text of its collection (hadith-api dataset, which follows
/// sunnah.com numbering). Grades other than Bukhari and Muslim are shown to the reader.
/// Add new entries only after checking the reference and the grade the same way.
/// </summary>
public static class HadithLibrary
{
    private const string Pbuh = "ﷺ";

    // Shared between prayers, so declared once.
    private static readonly Hadith CoolPrayers = new(
        "Whoever prays the two cool prayers, Fajr and Asr, will enter Paradise.", "Sahih al-Bukhari 574");

    private static readonly Hadith SeeYourLord = new(
        "If you are able not to miss the prayer before sunrise and the prayer before sunset, then do so. You will see your Lord as you see this full moon.",
        "Sahih al-Bukhari 554");

    private static readonly Hadith AngelsGather = new(
        "Angels take turns among you by night and by day, and they gather at Fajr and Asr. Those who stayed with you rise up, and Allah, who knows best, asks: \"How did you leave My servants?\" They say: \"We left them praying, and we came to them while they were praying.\"",
        "Sahih al-Bukhari 555");

    private static readonly Hadith IshaFajrCongregation = new(
        "Whoever prays Isha in congregation, it is as if he prayed half the night. Whoever prays Fajr in congregation, it is as if he prayed the whole night.",
        "Sahih Muslim 656");

    private static readonly Hadith HypocritesFajrIsha = new(
        "No prayer is heavier on the hypocrites than Fajr and Isha. If they knew the reward in them, they would come even if crawling.",
        "Sahih al-Bukhari 657");

    private static readonly Hadith OneRakahOfFajr = new(
        "Whoever catches one rak'ah of Fajr before sunrise has caught the Fajr prayer, and whoever catches one rak'ah of Asr before sunset has caught the Asr prayer.",
        "Sahih al-Bukhari 579, Sahih Muslim 608");

    private static readonly Hadith NeverMissedFour = new(
        "Aisha said: The Prophet " + Pbuh + " never missed four rak'ahs before Dhuhr and two rak'ahs before Fajr.",
        "Sahih al-Bukhari 1182");

    private static readonly Hadith TenRakahs = new(
        "Ibn Umar said: I remember ten rak'ahs from the Prophet " + Pbuh + ": two before Dhuhr and two after it, two after Maghrib in his house, two after Isha in his house, and two before Fajr.",
        "Sahih al-Bukhari 1181");

    private static readonly Hadith FiveAndFriday = new(
        "The five daily prayers, and one Friday prayer to the next, are an expiation for the sins between them, as long as major sins are avoided.",
        "Sahih Muslim 233");

    private static readonly IReadOnlyList<Hadith> Fajr = new[]
    {
        CoolPrayers,
        SeeYourLord,
        new Hadith("Whoever prays Fajr in congregation is under the protection of Allah.", "Sahih Muslim 657"),
        new Hadith("The two rak'ahs before Fajr are better than this world and everything in it.", "Sahih Muslim 725"),
        IshaFajrCongregation,
        AngelsGather,
        HypocritesFajrIsha,
        OneRakahOfFajr,
        NeverMissedFour
    };

    private static readonly IReadOnlyList<Hadith> Dhuhr = new[]
    {
        new Hadith("Whoever keeps four rak'ahs before Dhuhr and four after it, Allah will make him forbidden for the Fire.",
            "Jami at-Tirmidhi 428", "Sahih"),
        new Hadith("Whoever prays twelve rak'ahs of sunnah in a day and night, a house will be built for him in Paradise. (They include the sunnah of Dhuhr.)",
            "Sahih Muslim 728"),
        new Hadith("When the heat is intense, delay the Dhuhr prayer until it cools, for the intensity of heat is from the breath of Hell.",
            "Sahih al-Bukhari 533, Sahih Muslim 615"),
        new Hadith("Ibn Umar said: I prayed two rak'ahs with the Prophet " + Pbuh + " before Dhuhr and two after it.",
            "Sahih al-Bukhari 1172"),
        NeverMissedFour,
        new Hadith("Aisha said: Before Dhuhr the Prophet " + Pbuh + " used to pray four rak'ahs in my house, then go out and lead the people in prayer, then come in and pray two rak'ahs.",
            "Sahih Muslim 730")
    };

    private static readonly IReadOnlyList<Hadith> Jumuah = new[]
    {
        new Hadith("The best day on which the sun has risen is Friday. On it Adam was created, on it he entered Paradise, and on it he was taken out of it.",
            "Sahih Muslim 854"),
        new Hadith("Whoever bathes on Friday, purifies himself as much as he can, uses oil or perfume, goes to the prayer without pushing between two people, prays what was written for him and stays silent while the imam speaks, will be forgiven what is between that Friday and the previous one.",
            "Sahih al-Bukhari 883"),
        new Hadith("Whoever bathes on Friday and goes early, in the first hour it is as if he offered a camel, in the second a cow, in the third a horned ram, in the fourth a chicken, and in the fifth an egg.",
            "Sahih al-Bukhari 881"),
        new Hadith("Whoever performs wudu well, comes to the Friday prayer, listens and stays silent, will be forgiven what is between that Friday and the next, and three days more.",
            "Sahih Muslim 857"),
        FiveAndFriday,
        new Hadith("Whoever misses three Friday prayers in a row out of negligence, Allah will seal his heart.",
            "Sunan Abi Dawud 1052", "Hasan"),
        new Hadith("Anyone of you who comes to the Friday prayer should take a bath.", "Sahih al-Bukhari 877"),
        new Hadith("There is an hour on Friday in which a Muslim who is praying and asks Allah for something will surely be given it. The Prophet " + Pbuh + " showed with his hand how short that time is.",
            "Sahih al-Bukhari 935, Sahih Muslim 852"),
        new Hadith("On Friday the angels stand at the gate of the mosque and write down those who arrive, first to last: the earliest like one who offered a camel, then a cow, a ram, a chicken, an egg. When the imam comes out, they fold their pages and listen to the khutbah.",
            "Sahih al-Bukhari 929"),
        new Hadith("If you tell your companion \"Be quiet and listen\" while the imam is delivering the khutbah, you have done a wrong thing.",
            "Sahih al-Bukhari 934"),
        new Hadith("Ibn Umar said: I prayed with the Prophet " + Pbuh + " two rak'ahs after the Jumuah prayer.",
            "Sahih al-Bukhari 1169")
    };

    private static readonly IReadOnlyList<Hadith> Asr = new[]
    {
        CoolPrayers,
        SeeYourLord,
        AngelsGather,
        new Hadith("Whoever leaves the Asr prayer, his good deeds will be nullified.", "Sahih al-Bukhari 553"),
        new Hadith("Whoever misses the Asr prayer, it is as if he has lost his family and his wealth.", "Sahih Muslim 626"),
        OneRakahOfFajr,
        new Hadith("Anas said: The Prophet " + Pbuh + " used to pray Asr while the sun was still high and bright, so that a person could travel to al-Awali, miles away, and arrive while the sun was still high.",
            "Sahih al-Bukhari 550")
    };

    private static readonly IReadOnlyList<Hadith> Maghrib = new[]
    {
        new Hadith("Rafi bin Khadij said: We prayed Maghrib with the Prophet " + Pbuh + ", and afterwards one of us could leave and still see where his arrow would land.",
            "Sahih al-Bukhari 559"),
        new Hadith("My community will remain in goodness, or on the natural way, as long as they do not delay Maghrib until the stars are crowded in the sky.",
            "Sunan Abi Dawud 418", "Hasan"),
        new Hadith("Pray two rak'ahs before Maghrib. (He said it three times, then added:) for whoever wishes.",
            "Sahih al-Bukhari 1183"),
        new Hadith("Anas said: When the muadhdhin called the adhan, the Prophet's companions would hurry to the pillars of the mosque and pray two rak'ahs before Maghrib.",
            "Sahih al-Bukhari 625"),
        TenRakahs
    };

    private static readonly IReadOnlyList<Hadith> Isha = new[]
    {
        IshaFajrCongregation,
        HypocritesFajrIsha,
        new Hadith("None of the people of the earth is waiting for this prayer except you.", "Sahih al-Bukhari 566"),
        new Hadith("The Prophet " + Pbuh + " disliked sleeping before Isha and talking after it.", "Sahih al-Bukhari 568"),
        TenRakahs
    };

    // About prayer in general: used now and then so a prayer's own ahadith are not worn out.
    private static readonly IReadOnlyList<Hadith> General = new[]
    {
        new Hadith("If there were a river at the door of one of you and he bathed in it five times a day, would any dirt remain on him? That is the example of the five prayers, by which Allah wipes out sins.",
            "Sahih al-Bukhari 528"),
        new Hadith("Asked which deed is dearest to Allah, the Prophet " + Pbuh + " said: Prayer at its proper time. Then: kindness to parents.",
            "Sahih al-Bukhari 527"),
        new Hadith("Prayer in congregation is twenty-seven times better than prayer offered alone.", "Sahih al-Bukhari 645"),
        new Hadith("Pray as you have seen me pray.", "Sahih al-Bukhari 631"),
        FiveAndFriday,
        new Hadith("Islam is built on five: testifying that none has the right to be worshipped but Allah and that Muhammad is Allah's Messenger, establishing the prayer, giving zakat, Hajj, and fasting Ramadan.",
            "Sahih al-Bukhari 8"),
        new Hadith("Cleanliness is half of faith... and prayer is a light.", "Sahih Muslim 223"),
        new Hadith("Whoever purifies himself at home and then walks to a house of Allah to perform an obligatory prayer, one step wipes out a sin and the other raises him a rank.",
            "Sahih Muslim 666"),
        new Hadith("Whoever goes to the mosque in the morning or the afternoon, Allah prepares for him a place of hospitality in Paradise each time he goes.",
            "Sahih al-Bukhari 662"),
        new Hadith("Allah will shade seven on the Day when there is no shade but His, among them a man whose heart is attached to the mosques.",
            "Sahih al-Bukhari 660"),
        new Hadith("Whoever performs wudu like mine and prays two rak'ahs without letting his mind wander to other things, his past sins will be forgiven.",
            "Sahih al-Bukhari 159"),
        new Hadith("Straighten your rows, for straightening the rows is part of a perfect prayer.", "Sahih al-Bukhari 723"),
        new Hadith("Whoever glorifies Allah thirty-three times after every prayer, praises Him thirty-three times and declares His greatness thirty-three times, and completes the hundred with the words of tawhid, his sins will be forgiven even if they are like the foam of the sea.",
            "Sahih Muslim 597"),
        new Hadith("The time of Fajr lasts until the sun begins to rise, Dhuhr until Asr comes, Asr until the sun turns yellow, Maghrib until the twilight has gone, and Isha until half of the night has passed.",
            "Sahih Muslim 612")
    };

    /// <summary>Every hadith once, with the group it first appears in, for the Settings list.</summary>
    public static IReadOnlyList<(string Group, Hadith Item)> Catalog { get; } = BuildCatalog();

    private static IReadOnlyList<(string Group, Hadith Item)> BuildCatalog()
    {
        var seen = new HashSet<string>();
        var result = new List<(string, Hadith)>();
        foreach (var (name, list) in new[]
                 {
                     ("Fajr", Fajr), ("Dhuhr", Dhuhr), ("Jumuah", Jumuah), ("Asr", Asr),
                     ("Maghrib", Maghrib), ("Isha", Isha), ("Any prayer", General)
                 })
        {
            foreach (var hadith in list)
            {
                if (seen.Add(hadith.Source))
                {
                    result.Add((name, hadith));
                }
            }
        }

        return result;
    }

    private static readonly Random Random = new();

    private static IReadOnlyList<Hadith> OwnList(Prayer prayer, bool jumuah) => jumuah ? Jumuah : prayer switch
    {
        Prayer.Fajr => Fajr,
        Prayer.Dhuhr => Dhuhr,
        Prayer.Asr => Asr,
        Prayer.Maghrib => Maghrib,
        Prayer.Isha => Isha,
        _ => General
    };

    /// <summary>Everything a reminder for this prayer may show: its own ahadith plus the general
    /// ones, minus any the user switched off.</summary>
    public static IReadOnlyList<Hadith> AvailableFor(Prayer prayer, bool jumuah, ICollection<string>? disabled)
        => OwnList(prayer, jumuah).Concat(General)
            .Where(h => disabled is null || !disabled.Contains(h.Source))
            .DistinctBy(h => h.Source)
            .ToList();

    /// <summary>
    /// Picks the hadith for a reminder. <paramref name="lastShown"/> remembers, for every hadith
    /// ever shown at ANY prayer, a counter of when it was shown (higher = more recent). A hadith
    /// that has not been shown yet always comes first (mostly the prayer's own, sometimes a
    /// general one). Once all of them have been shown, the one shown longest ago comes next, so
    /// nothing repeats at any prayer until the others have had their turn. The dictionary is
    /// updated here and saved by the caller. Returns null when everything is switched off.
    /// </summary>
    public static Hadith? Pick(Prayer prayer, bool jumuah, ICollection<string>? disabled,
        IDictionary<string, long> lastShown)
    {
        var own = OwnList(prayer, jumuah);
        var available = AvailableFor(prayer, jumuah, disabled);
        if (available.Count == 0)
        {
            return null;
        }

        lock (Random)
        {
            Hadith choice;
            var unseen = available.Where(h => !lastShown.ContainsKey(h.Source)).ToList();
            if (unseen.Count > 0)
            {
                var ownUnseen = unseen.Where(h => own.Contains(h)).ToList();
                var generalUnseen = unseen.Where(h => !own.Contains(h)).ToList();
                var from = ownUnseen.Count > 0 && (generalUnseen.Count == 0 || Random.Next(100) < 65)
                    ? ownUnseen
                    : generalUnseen;
                choice = from[Random.Next(from.Count)];
            }
            else
            {
                var oldest = available.Min(h => lastShown[h.Source]);
                var candidates = available.Where(h => lastShown[h.Source] == oldest).ToList();
                choice = candidates[Random.Next(candidates.Count)];
            }

            lastShown[choice.Source] = (lastShown.Count == 0 ? 0 : lastShown.Values.Max()) + 1;
            return choice;
        }
    }
}
