using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Serialization;
using GiftPinball;
using System.Runtime.InteropServices.JavaScript;

namespace PinballWeb;

[SupportedOSPlatform("browser")]
public static partial class BrowserGame
{
    private const double Tick = 1.0 / 120;
    private const double MinimumPower = .025;
    private static readonly Random Random = new();
    private static readonly List<ImpactData> Impacts = new(12);
    private static DrawSession session;
    private static PinballGame game;
    private static double leftover, hitStop, hitCooldown;
    private static bool retry;
    private static WinData winner;

    [JSExport]
    public static string Open(string saved)
    {
        session = ReadSession(saved);
        if (session.BoardSeed == 0)
            session.BoardSeed = Seed();
        if (session.DeviceSeed == 0)
            session.DeviceSeed = Seed();
        game = new PinballGame(Random, MakeBoard());
        game.Impact += OnImpact;
        game.RailReturned += () => retry = true;
        PrepareTurn();
        return State(true);
    }

    [JSExport]
    public static string SaveSettings(int people, string playerList, string giftList, bool specifiedOrder)
    {
        if (Running || winner != null)
            return State(false, "이번 발사가 끝난 뒤 설정을 바꿀 수 있어요.");
        if (people < 1 || people > DrawSession.MaximumParticipants)
            return State(false, "참여 인원은 1~999로 입력하세요.");
        if (!ReadNumbers(playerList, people, out List<int> players))
            return State(false, "참여 번호를 인원수에 맞춰 1~999의 서로 다른 숫자로 입력하세요.");
        if (!ReadNumbers(giftList, people, out List<int> gifts))
            return State(false, "선물 번호를 인원수에 맞춰 1~999의 서로 다른 숫자로 입력하세요.");

        var next = new DrawSession
        {
            Participants = people, PrizeCount = people, PlayerNumbers = players, GiftNumbers = gifts
        };
        if (specifiedOrder)
            next.Preset.AddRange(next.GiftPool);
        if (!next.PoolCanStart)
            return State(false, "혼자 할 때는 참여 번호와 다른 선물 번호를 정하세요.");
        if (next.PresetOwnGift)
            return State(false, "지정 순서에 자기 번호가 있습니다. 선물 순서를 바꾸세요.");

        bool same = next.Participants == session.Participants && next.PrizeCount == session.PrizeCount
            && next.PlayerOrder.SequenceEqual(session.PlayerOrder) && next.GiftPool.SequenceEqual(session.GiftPool)
            && next.Preset.SequenceEqual(session.Preset);
        if (same)
            return State(false);
        next.BoardSeed = Seed();
        next.DeviceSeed = Seed();
        session = next;
        Rebuild();
        return State(true);
    }

    [JSExport]
    public static string ResetSession()
    {
        if (Running || winner != null || !session.PoolCanStart)
            return State(false);
        session.Drawn.Clear();
        if (session.PresetOwnGift)
            session.Preset.Clear();
        session.BoardSeed = Seed();
        session.DeviceSeed = Seed();
        Rebuild();
        return State(true);
    }

    [JSExport]
    public static string Reposition()
    {
        if (!Running && winner == null && session.CanDraw)
        {
            session.DeviceSeed = Seed();
            Rebuild();
            return State(true);
        }
        return State(false);
    }

    [JSExport]
    public static string Next()
    {
        if (winner != null)
            PrepareTurn();
        return State(false);
    }

    [JSExport]
    public static string Read() => State(false);

    [JSExport]
    public static bool Launch(double power)
    {
        if (!double.IsFinite(power) || power < MinimumPower || game.State != BallState.Ready
            || winner != null || !session.CanDraw)
            return false;
        retry = false;
        leftover = hitStop = hitCooldown = 0;
        game.Launch(PinballGame.Clamp(power, 0, 1));
        return true;
    }

    [JSExport]
    public static string Advance(double elapsed)
    {
        if (Running && double.IsFinite(elapsed))
        {
            leftover += PinballGame.Clamp(elapsed, 0, .10);
            while (leftover >= Tick && Running)
            {
                leftover -= Tick;
                hitCooldown = Math.Max(0, hitCooldown - Tick);
                if (hitStop > 0)
                {
                    hitStop = Math.Max(0, hitStop - Tick);
                    continue;
                }
                game.Step(Tick / 2);
                if (Running)
                    game.Step(Tick / 2);
                if (game.State == BallState.Finished && winner == null && game.CapturedGift is int gift)
                {
                    int player = session.PlayerAt(session.Drawn.Count);
                    session.ClaimGift(gift);
                    winner = new WinData(player, gift, session.Complete);
                }
            }
        }
        double blend = Running && hitStop <= 0 ? Math.Min(1, leftover / (Tick / 2)) : 1;
        V2 position = game.PreviousPosition + (game.Position - game.PreviousPosition) * blend;
        double height = game.PreviousHeight + (game.BallHeight - game.PreviousHeight) * blend;
        var frame = new FrameData(game.State.ToString(), Point(position), height, Point(game.Direction), game.Speed, game.Spin,
            game.GateOpening, game.PullOnRelease, game.RotorAngles, game.RollingBack, retry, winner, Impacts.ToArray());
        Impacts.Clear();
        return JsonSerializer.Serialize(frame, BrowserJson.Default.FrameData);
    }

    private static bool Running => game.State is BallState.Rail or BallState.Playing or BallState.Warping or BallState.Draining;
    private static int Seed() => Random.Next(1, int.MaxValue);
    private static BoardLayout MakeBoard() => new(session.GiftPool, session.BoardSeed, session.DeviceSeed);

    private static void Rebuild()
    {
        game.SetBoard(MakeBoard());
        PrepareTurn();
    }

    private static void PrepareTurn()
    {
        game.Reset();
        game.ConfigureTurn(session.EligibleGifts());
        leftover = hitStop = hitCooldown = 0;
        retry = false;
        winner = null;
        Impacts.Clear();
    }

    private static void OnImpact(PinballImpact impact)
    {
        if (Impacts.Count < 24)
            Impacts.Add(new ImpactData(Point(impact.Position), Point(impact.Normal), impact.Impulse,
                impact.Kind.ToString(), impact.Bumper));
        if (hitCooldown <= 0 && impact.Impulse > 11 && impact.Kind is not (ContactKind.Spring or ContactKind.PortalIn
            or ContactKind.PortalOut or ContactKind.ReturnPortal or ContactKind.Unstick))
        {
            hitStop = PinballGame.Clamp((impact.Impulse - 8) * .0023, .012, .042);
            hitCooldown = .29;
        }
    }

    private static string State(bool includeBoard, string error = null)
    {
        var saved = new SavedData(session.Participants, session.PrizeCount, session.PlayerNumbers,
            session.GiftNumbers, session.Preset, session.Drawn, session.BoardSeed, session.DeviceSeed);
        var current = new SessionData(saved, session.PlayerOrder.ToArray(), session.EligibleGifts().ToArray(),
            session.Complete, session.PoolCanStart, session.PresetOwnGift);
        BoardData board = includeBoard ? SerializeBoard() : null;
        return JsonSerializer.Serialize(new ViewData(current, board, error), BrowserJson.Default.ViewData);
    }

    private static PointData Point(V2 position) => new(position.X, position.Depth);

    private static BoardData SerializeBoard()
    {
        BoardLayout b = game.Board;
        PointData[] Map(IEnumerable<V2> values) => values.Select(Point).ToArray();
        return new BoardData(b.Left, b.Right, b.Separator, b.LaunchX, PinballGame.FieldTop, PinballGame.BendStart,
            PinballGame.BendEnd, Point(b.GateHinge), Point(b.GateTip), Point(b.SidePortal), Point(b.SidePortalExit),
            b.LanePitch, b.Numbers, Map(Enumerable.Range(0, b.Numbers.Length).Select(b.Cup)),
            Map(Enumerable.Range(0, b.Numbers.Length).Select(b.ReturnMouth)),
            b.Rails.Select(Map).ToArray(), b.Bumpers.Select(p => new PegData(Point(p.Center), p.Radius, p.IsPost)).ToArray(),
            Map(b.BoostPads), Map(b.BoostAims), Map(b.Rotors), Map(b.Magnets), b.MagnetPolarity,
            b.Slingshots.Select(Map).ToArray());
    }

    private static DrawSession ReadSession(string json)
    {
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                SavedData saved = JsonSerializer.Deserialize(json, BrowserJson.Default.SavedData);
                if (saved != null)
                {
                    var restored = new DrawSession
                    {
                        Participants = saved.Participants, PrizeCount = saved.PrizeCount,
                        PlayerNumbers = saved.PlayerNumbers, GiftNumbers = saved.GiftNumbers,
                        Preset = saved.Preset, Drawn = saved.Drawn, BoardSeed = saved.BoardSeed, DeviceSeed = saved.DeviceSeed
                    };
                    if (restored.IsValid())
                        return restored;
                }
            }
            catch (JsonException) { }
        }
        return new DrawSession();
    }

    private static bool ReadNumbers(string text, int count, out List<int> numbers)
    {
        numbers = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        string[] entries = text.Split(new[] { ',', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (entries.Length != count)
            return false;
        var seen = new HashSet<int>();
        numbers = new List<int>(count);
        foreach (string entry in entries)
        {
            if (!int.TryParse(entry, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                || number < 1 || number > DrawSession.MaximumParticipants || !seen.Add(number))
                return false;
            numbers.Add(number);
        }
        return true;
    }
}

internal sealed record SavedData(int Participants, int PrizeCount, List<int> PlayerNumbers, List<int> GiftNumbers,
    List<int> Preset, List<int> Drawn, int BoardSeed, int DeviceSeed);
internal sealed record SessionData(SavedData Saved, int[] Order, int[] Eligible, bool Complete, bool PoolCanStart, bool InvalidPreset);
internal sealed record ViewData(SessionData Session, BoardData Board, string Error);
internal sealed record WinData(int Player, int Gift, bool Complete);
internal readonly record struct PointData(double X, double Depth);
internal readonly record struct PegData(PointData Center, double Radius, bool IsPost);
internal sealed record ImpactData(PointData Position, PointData Normal, double Impulse, string Kind, int Bumper);
internal sealed record FrameData(string State, PointData Position, double Height, PointData Direction, double Speed, double Spin,
    double Gate, double Recoil, double[] Rotors, bool RollingBack, bool Retry, WinData Winner, ImpactData[] Impacts);
internal sealed record BoardData(double Left, double Right, double Separator, double LaunchX, double FieldTop,
    double BendStart, double BendEnd, PointData GateHinge, PointData GateTip, PointData SidePortal, PointData SidePortalExit, double LanePitch,
    int[] Numbers, PointData[] Cups, PointData[] ReturnMouths, PointData[][] Rails, PegData[] Bumpers,
    PointData[] BoostPads, PointData[] BoostAims, PointData[] Rotors, PointData[] Magnets, double[] MagnetPolarity, PointData[][] Slingshots);

[JsonSerializable(typeof(ViewData))]
[JsonSerializable(typeof(FrameData))]
[JsonSerializable(typeof(SavedData))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal partial class BrowserJson : JsonSerializerContext { }
