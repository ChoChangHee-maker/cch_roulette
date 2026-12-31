using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GiftPinball;

internal static class Verification
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Assembly Product = typeof(DrawSession).Assembly;

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.Contains("--live")) return LiveVerification.Run();
            VerifySweep();
            VerifyDevices();
            VerifyPhysics();
            VerifyDraws();
            VerifyWindowComposition();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void VerifySweep()
    {
        Type vector = Product.GetType("GiftPinball.V2", true);
        Type capsule = Product.GetType("GiftPinball.Capsule", true);
        Type surface = Product.GetType("GiftPinball.Surface", true);
        Type kind = Product.GetType("GiftPinball.ContactKind", true);
        object V(double x, double depth) => Activator.CreateInstance(vector, x, depth);
        object steel = surface.GetField("Steel").GetValue(null);
        object rail = Enum.Parse(kind, "Rail");
        object segment = Activator.CreateInstance(capsule, V(-2, 5), V(2, 5), .10, steel, rail, -1);
        object tower = Activator.CreateInstance(capsule, V(0, 5), V(0, 5), .45, steel, rail, -1);
        MethodInfo sweep = capsule.GetMethod("Sweep");

        double HitTime(object collider, object start, object travel)
        {
            object[] args = { start, travel, .195, null };
            Require((bool)sweep.Invoke(collider, args), "Expected a swept hit.");
            return (double)args[3].GetType().GetProperty("Time").GetValue(args[3]);
        }

        Require(Math.Abs(HitTime(segment, V(0, -16), V(0, 42)) - (21 - .295) / 42) < .0001, "Rail face high-speed contact.");
        Require(Math.Abs(HitTime(tower, V(-40, 5), V(80, 0)) - (40 - .645) / 80) < .0001, "Bumper high-speed contact.");
        Require(HitTime(segment, V(2.21, 0), V(0, 10)) < .5, "Rounded end cap captured");
        Require(HitTime(segment, V(.2, 4.96), V(0, .10)) == 0, "Initial penetration recovered.");
        object[] miss = { V(2.40, 0), V(0, 10), .195, null };
        Require(!(bool)sweep.Invoke(segment, miss), "A pass outside the rounded collider must stay clear.");
        Console.WriteLine("CCD face, rounded ends, posts, initial penetration and clear paths passed.");
    }

    private static void VerifyDevices()
    {
        Type type = Product.GetType("GiftPinball.PinballGame", true);
        PropertyInfo position = type.GetProperty("Position"), state = type.GetProperty("State");
        var speed = type.GetField("velocity", Private);
        var step = type.GetMethod("Step");
        var reset = type.GetMethod("Reset");
        var x = position.PropertyType.GetProperty("X");
        var depth = position.PropertyType.GetProperty("Depth");
        object V(double a, double b) => Activator.CreateInstance(position.PropertyType, a, b);
        object game = Activator.CreateInstance(type, new Random(700));
        var cues = new List<string>();
        var impacts = type.GetEvent("Impact");
        Type delegateType = impacts.EventHandlerType;
        var arg = System.Linq.Expressions.Expression.Parameter(delegateType.GetMethod("Invoke").GetParameters()[0].ParameterType, "impact");
        Action<object> received = impact => cues.Add(impact.GetType().GetProperty("Kind").GetValue(impact).ToString());
        var invoke = System.Linq.Expressions.Expression.Invoke(System.Linq.Expressions.Expression.Constant(received),
            System.Linq.Expressions.Expression.Convert(arg, typeof(object)));
        impacts.AddEventHandler(game, System.Linq.Expressions.Expression.Lambda(delegateType, invoke, arg).Compile());

        void Place(double a, double b, double vx, double vd)
        {
            reset.Invoke(game, null);
            cues.Clear();
            state.SetValue(game, Enum.Parse(state.PropertyType, "Playing"));
            position.SetValue(game, V(a, b));
            speed.SetValue(game, V(vx, vd));
        }

        void Advance(int count)
        {
            var tick = new object[] { 1.0 / 240 };
            for (int i = 0; i < count; i++) step.Invoke(game, tick);
        }

        object mouth = type.GetField("WormholeIn").GetValue(null);
        double mouthX = (double)x.GetValue(mouth), mouthDepth = (double)depth.GetValue(mouth);
        object outlet = type.GetField("WormholeOut").GetValue(null);
        double outletX = (double)x.GetValue(outlet);
        Place(mouthX, mouthDepth, 0, -9);
        Advance(1);
        Require(state.GetValue(game).ToString() == "Warping" && cues.Contains("PortalIn"), "Entry hole engages the tunnel.");
        Advance(150);
        object after = position.GetValue(game);
        Require((double)depth.GetValue(after) > 11.0 && Math.Abs((double)x.GetValue(after) - outletX) < 1.0 && cues.Count(c => c == "PortalOut") == 1, "The ball emerges in the upper section.");
        position.SetValue(game, V(mouthX, mouthDepth));
        Advance(22);
        Require(cues.Count(c => c == "PortalIn") == 1, "A wormhole cannot loop indefinitely.");

        Place(-.34, 9.17, .1, -.5);
        Advance(2);
        object boosted = speed.GetValue(game);
        Require(Math.Abs((double)depth.GetValue(boosted)) > 6 && cues.Contains("Booster"), "A yellow accelerator changes the ball's speed.");
        position.SetValue(game, V(-.34, 9.17));
        Advance(5);
        Require(cues.Count(c => c == "Booster") == 1, "A booster only fires once per ball.");

        Place(1.27 + .48 * Math.Cos(-.54) + .36 * Math.Sin(.54), 14.10 + .48 * Math.Sin(-.54) + .36 * Math.Cos(.54),
              -13 * Math.Sin(.54), -13 * Math.Cos(.54));
        Advance(12);
        Require(cues.Contains("Spinner"), "Rotating hardware physically reflects the ball.");

        Place(3.22, 6.25, 0, -14);
        Advance(60);
        Require(cues.Contains("Slingshot"), "Triangular slingshot responds to impact.");
        Console.WriteLine("Wormhole transport and one-use limit, accelerator force, spinner and slingshot collisions passed.");
    }

    private static void VerifyPhysics()
    {
        Type type = Product.GetType("GiftPinball.PinballGame", true);
        MethodInfo reset = type.GetMethod("Reset"), launch = type.GetMethod("Launch"), step = type.GetMethod("Step");
        PropertyInfo state = type.GetProperty("State"), position = type.GetProperty("Position");
        PropertyInfo x = position.PropertyType.GetProperty("X"), depth = position.PropertyType.GetProperty("Depth");
        object game = Activator.CreateInstance(type, new Random(421));
        const double tick = 1 / 240.0;
        var arguments = new object[] { tick };

        void CheckGate(object current)
        {
            double d = (double)depth.GetValue(current), sx = (double)x.GetValue(current);
            double gateDepth = d - 3.65;
            double boundary = gateDepth <= 10.29 ? 3.0 : gateDepth <= 10.79 ? 3.0 - (gateDepth - 10.29) * .36
                : gateDepth <= 11.15 ? 2.82 - (gateDepth - 10.79) * (.47 / .36) : 2.35 + (gateDepth - 11.15) * (.89 / 1.61);
            Require(sx < boundary + 1.20 + .03, $"Entered the launcher from the stage at ({sx:F3}, {d:F3}).");
        }

        var completed = new List<double>();
        var naturalWarps = 0;
        var leftRoutes = 0;
        var rightRoutes = 0;
        var patterns = new HashSet<int>();
        int returned = 0;
        double lowestSuccess = 1, highestFailure = 0;

        for (int round = 0; round < 360; round++)
        {
            double power = .025 + .975 * (round % 24) / 23;
            reset.Invoke(game, null);
            launch.Invoke(game, new object[] { power });
            double elapsed = 0;
            double maxDepth = 0;
            bool passed = false, rolledBack = false, leftRoute = false, rightRoute = false;
            double prior = 1.03;
            string phase = state.GetValue(game).ToString();
            while (elapsed < 29 && phase != "Finished" && phase != "Ready")
            {
                elapsed += tick;
                step.Invoke(game, arguments);
                phase = state.GetValue(game).ToString();
                object location = position.GetValue(game);
                double d = (double)depth.GetValue(location);
                if (phase == "Rail")
                {
                    if (d < prior - .00005)
                        rolledBack = true;
                    maxDepth = Math.Max(maxDepth, d);
                    prior = d;
                }
                if (phase == "Playing")
                {
                    passed = true;
                    CheckGate(location);
                    if (d is > 4 and < 11.2)
                    {
                        double laneX = (double)x.GetValue(location);
                        leftRoute |= laneX < -4.10;
                        rightRoute |= laneX > 2.80;
                    }
                }
            }

            if (passed)
            {
                Require(phase == "Finished", $"Power {power:F3} reached the stage but did not finish.");
                Require(!rolledBack, "A successful launch must carry forward over the crest.");
                completed.Add(elapsed);
                bool warped = (bool)type.GetField("wormholeUsed", Private).GetValue(game);
                int pads = (int)type.GetField("boostedPads", Private).GetValue(game);
                if (warped) naturalWarps++;
                if (leftRoute) leftRoutes++;
                if (rightRoute) rightRoutes++;
                patterns.Add(pads | (warped ? 8 : 0) | (leftRoute ? 16 : 0) | (rightRoute ? 32 : 0));
                lowestSuccess = Math.Min(lowestSuccess, power);
            }
            else
            {
                Require(phase == "Ready" && rolledBack && maxDepth > 1.03 && maxDepth < 15.49, "Short shot climbs and rolls back without entering the stage.");
                object end = position.GetValue(game);
                Require(Math.Abs((double)x.GetValue(end) - 4.87) < .0001 && Math.Abs((double)depth.GetValue(end) - 1.03) < .0001,
                    "A short shot returns exactly to the plunger.");
                returned++;
                highestFailure = Math.Max(highestFailure, power);
            }
        }

        Require(completed.Count > 100 && returned > 100 && highestFailure < lowestSuccess, "Analog powers split cleanly into launch and retry.");
        reset.Invoke(game, null);
        state.SetValue(game, Enum.Parse(state.PropertyType, "Playing"));
        position.SetValue(game, Activator.CreateInstance(position.PropertyType, 3.0, 15.27));
        type.GetField("velocity", Private).SetValue(game, Activator.CreateInstance(position.PropertyType, 31.0, 10.0));
        for (int frame = 0; frame < 180; frame++)
        {
            step.Invoke(game, arguments);
            if (state.GetValue(game).ToString() == "Playing")
                CheckGate(position.GetValue(game));
        }

        Type railType = Product.GetType("GiftPinball.LaunchRail", true);
        object rail = Activator.CreateInstance(railType);
        var loadRail = railType.GetMethod("Load");
        var stepRail = railType.GetMethod("Step");
        var railDepth = railType.GetProperty("Depth");
        var railVelocity = railType.GetProperty("Velocity");
        (bool Exited, double Depth, double Speed) MeasureRail(double power)
        {
            loadRail.Invoke(rail, new object[] { power });
            double furthest = 0;
            for (int index = 0; index < 1800; index++)
            {
                string outcome = stepRail.Invoke(rail, arguments).ToString();
                furthest = Math.Max(furthest, (double)railDepth.GetValue(rail));
                if (outcome != "Moving")
                    return (outcome == "Exited", furthest, (double)railVelocity.GetValue(rail));
            }
            throw new InvalidOperationException("Rail failed to settle.");
        }

        var shortShot = MeasureRail(.20);
        var mediumShot = MeasureRail(.41);
        var stronger = MeasureRail(.68);
        var strongest = MeasureRail(1);
        Require(!shortShot.Exited && !mediumShot.Exited && mediumShot.Depth > shortShot.Depth + 2,
            "Short shots fall back from different points on the incline.");
        Require(stronger.Exited && strongest.Exited && strongest.Speed > stronger.Speed * 1.45, "Different release energies produce different exit speeds.");
        double lower = .41, upper = .68;
        for (int index = 0; index < 14; index++)
        {
            double probe = (lower + upper) * .5;
            if (MeasureRail(probe).Exited) upper = probe;
            else lower = probe;
        }
        Console.WriteLine($"360 shots: {returned} rolled back, {completed.Count} entered and drained ({completed.Min():F2}–{completed.Max():F2}s; median {completed.OrderBy(t => t).ElementAt(completed.Count / 2):F2}s). Natural wormholes {naturalWarps}. Side routes L/R {leftRoutes}/{rightRoutes}. {patterns.Count} distinct lane/device combinations. No stage re-entry.");
        Console.WriteLine($"Rail crest at {upper:P2}. 20%/41% turns at depth {shortShot.Depth:F2}/{mediumShot.Depth:F2}. 68%/100% exit speeds {stronger.Speed:F2}/{strongest.Speed:F2}.");
    }

    private static void VerifyDraws()
    {
        var full = new DrawSession { Participants = 999, PrizeCount = 999 };
        var random = new Random(12);
        var results = Enumerable.Range(0, 999).Select(_ => full.Draw(random)).ToArray();
        Require(full.Complete && full.IsValid() && results.Distinct().Count() == 999, "Random drawing without duplicates.");

        var preset = new DrawSession { Participants = 20, PrizeCount = 3 };
        preset.Preset.AddRange(new[] { 17, 3, 11 });
        Require(preset.IsValid(), "Valid preset.");
        Require(preset.Draw(random) == 17 && preset.Draw(random) == 3, "Preset order.");
        var storeType = Product.GetType("GiftPinball.SessionStore", true);
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Guid.NewGuid().ToString("N"));
        object store = Activator.CreateInstance(storeType, folder);
        MethodInfo save = storeType.GetMethod("Save"), load = storeType.GetMethod("Load");
        save.Invoke(store, new object[] { preset });
        var restored = (DrawSession)load.Invoke(store, null);
        Require(restored.Drawn.SequenceEqual(new[] { 17, 3 }), "Restore partial session.");
        Require(restored.Draw(random) == 11 && restored.Complete, "Preset result after reopening.");
        save.Invoke(store, new object[] { restored });
        Require(((DrawSession)load.Invoke(store, null)).Complete, "Atomic replacement.");

        preset.Preset[1] = 17;
        Require(!preset.IsValid(), "Duplicate preset rejected.");
        preset.Preset[1] = 21;
        Require(!preset.IsValid(), "Out-of-range preset rejected.");
        var run = new DrawSession
        {
            Participants = 4, PrizeCount = 4,
            PlayerNumbers = new List<int> { 3, 1, 4, 2 },
            GiftNumbers = new List<int> { 11, 14, 18, 24 }
        };
        Require(run.IsValid() && run.PlayerOrder.SequenceEqual(new[] { 3, 1, 4, 2 }), "Registered turn order.");
        Require(run.Draw(random) > 0 && run.PlayerAt(1) == 1, "Custom first turn advances.");
        save.Invoke(store, new object[] { run });
        var resumed = (DrawSession)load.Invoke(store, null);
        Require(resumed.Drawn.Count == 1 && resumed.PlayerAt(resumed.Drawn.Count) == 1, "Current player restored with history.");
        while (!resumed.Complete)
            resumed.Draw(random);
        Require(resumed.Drawn.OrderBy(number => number).SequenceEqual(new[] { 11, 14, 18, 24 }), "Every participant gets one distinct registered gift.");
        resumed.PlayerNumbers[1] = 3;
        Require(!resumed.IsValid(), "Duplicate participant number is invalid.");
        for (int seed = 0; seed < 1500; seed++)
        {
            var trial = new DrawSession { Participants = 4, PrizeCount = 4, PlayerNumbers = new List<int> { 3, 1, 4, 2 } };
            var rng = new Random(seed);
            for (int turn = 0; turn < trial.PrizeCount; turn++)
                Require(trial.Draw(rng) != trial.PlayerAt(turn), $"Self-match in round {seed}, player {turn}.");
            Require(trial.Complete && trial.Drawn.Distinct().Count() == 4, "All four got unique gifts.");
        }

        var deadEnd = new DrawSession { Participants = 4, PrizeCount = 4, Drawn = new List<int> { 2, 3, 1 } };
        Require(deadEnd.IsValid() && !deadEnd.CanDraw, "A legacy last-player dead end remains readable and is blocked.");
        var doubleCheck = new DrawSession { Participants = 4, PrizeCount = 4, Drawn = new List<int> { 2, 1 } };
        Require(doubleCheck.Draw(random) == 4 && doubleCheck.Draw(random) == 3, "Reserve the last player's eligible gift.");
        var two = new DrawSession { Participants = 2, PrizeCount = 2 };
        Require(two.Draw(random) == 2 && two.Draw(random) == 1, "Two-person exchange.");
        var single = new DrawSession { Participants = 1, PrizeCount = 1 };
        Require(!single.PoolCanStart && !single.CanDraw, "A single self-number cannot be assigned.");
        single.GiftNumbers = new List<int> { 2 };
        Require(single.PoolCanStart && single.Draw(random) == 2, "A distinct single gift remains supported.");
        var fixedOrder = new DrawSession { Participants = 4, PrizeCount = 4, Preset = new List<int> { 2, 1, 3, 4 } };
        Require(fixedOrder.PresetOwnGift && !fixedOrder.CanDraw, "A forced self-match is rejected.");
        Console.WriteLine("1,500 four-player derangements, two-person exchange, checked presets and legacy last-turn dead end passed.");


    }

    private static void VerifyWindowComposition()
    {
        var app = new App();
        app.InitializeComponent();
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Guid.NewGuid().ToString("N"));
        object store = Activator.CreateInstance(Product.GetType("GiftPinball.SessionStore", true), folder);
        var window = (MainWindow)typeof(MainWindow).GetConstructors(Private).Single().Invoke(new[] { store });
        var root = (FrameworkElement)window.Content;
        Require(window.Title == "디집어지는 개발관리부 선물교환식", "The requested event title is visible in the window.");
        foreach (string name in new[] { "EventTitle", "ResultNumber", "LatestWinner", "StageLabel" })
            Require(((TextBlock)window.FindName(name)).FontFamily.Source == "Gungsuh", $"{name} uses Gungsuh.");
        Require(((Button)window.FindName("SettingsButton")).FontFamily.Source == "Gungsuh", "Buttons use Gungsuh.");
        Require(((TextBox)window.FindName("ParticipantsInput")).FontFamily.Source == "Gungsuh", "Settings fields use Gungsuh.");
        using (var art = Application.GetResourceStream(new Uri("/GiftPinball;component/PlayfieldArtwork.png", UriKind.Relative)).Stream)
            Require(art.Length > 2000000, "Original playfield artwork is embedded.");
        Render(root, 1200, 780, "ready.png");
        Render(root, 810, 580, "compact.png");

        FrameworkElement start = (FrameworkElement)window.FindName("SettingsButton");
        Require(start.IsEnabled, "Settings is reachable.");
        Call(window, "OpenSettings", null, null);
        var participants = (TextBox)window.FindName("ParticipantsInput");
        var players = (TextBox)window.FindName("PlayerNumbersInput");
        var prizes = (TextBox)window.FindName("GiftNumbersInput");
        var check = (CheckBox)window.FindName("PresetCheck");

        participants.Text = "4";
        players.Text = "3, 3, 4, 2";
        prizes.Text = "14, 12, 17, 19";
        check.IsChecked = true;
        Call(window, "ApplySettings", null, null);
        Require(((TextBlock)window.FindName("SettingsError")).Visibility == Visibility.Visible, "Duplicate registration validation.");
        players.Text = "3, 1, 4, 2";
        Call(window, "ApplySettings", null, null);
        Require(((FrameworkElement)window.FindName("SettingsScreen")).Visibility == Visibility.Collapsed, "Valid settings can be applied.");
        Require(((TextBlock)window.FindName("ParticipantLabel")).Text == "4명", "Participant total changes.");
        Require(((TextBlock)window.FindName("StageLabel")).Text.StartsWith("3번 참가자 차례"), "The first player is shown.");
        Require(((TextBlock)window.FindName("ModeLabel")).Text.Contains("지정 순서"), "Preset mode is identified.");
        Call(window, "ToggleAudio", null, null);

        var scene = typeof(MainWindow).GetField("scene", Private).GetValue(window);
        var pulse = scene.GetType().GetMethod("Pulse");
        var lamps = (SolidColorBrush[])scene.GetType().GetField("lamps", Private).GetValue(scene);
        var baseColors = lamps.Select(lamp => lamp.Color).ToArray();
        for (int index = 0; index < lamps.Length; index++)
            pulse.Invoke(scene, new object[] { index });

        var frameConstructor = typeof(RenderingEventArgs).GetConstructor(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(TimeSpan) }, null);
        typeof(MainWindow).GetField("previousFrame", Private).SetValue(window, null);
        double frameSeconds = 1;
        void RenderFrame()
        {
            var frame = frameConstructor.Invoke(new object[] { TimeSpan.FromSeconds(frameSeconds) });
            Call(window, "AdvanceSimulation", 1.0 / 60);
            Call(window, "RenderFrame", null, frame);
            frameSeconds += 1.0 / 60;
        }

        RenderFrame();
        RenderFrame();
        Require(lamps.Select(lamp => lamp.Color).Where((color, index) => color != baseColors[index]).Count() == lamps.Length,
            "All bumper lights can change while rendering.");
        for (int frame = 0; frame < 30; frame++)
            RenderFrame();
        Require(lamps.Select(lamp => lamp.Color).SequenceEqual(baseColors), "All bumper lights return to their resting colors.");

        typeof(MainWindow).GetField("power", Private).SetValue(window, .29);
        Call(window, "LaunchIfCharged");
        var notice = (TextBlock)window.FindName("LaunchTitle");
        for (int frame = 0; frame < 300 && !notice.Text.Contains("부족했어요"); frame++)
            RenderFrame();
        Require(notice.Text.Contains("부족했어요"), "A shot that falls back offers a same-player retry.");
        Require(((TextBlock)window.FindName("StageLabel")).Text.StartsWith("3번 참가자 차례"), "A short shot preserves the active player.");
        Require(((TextBlock)window.FindName("HistoryCount")).Text == "0 / 4", "A short shot does not draw a gift.");

        int[] numberedGifts = { 14, 12, 17, 19 };
        int[] turnOrder = { 3, 1, 4, 2 };
        for (int turn = 0; turn < numberedGifts.Length; turn++)
        {
            int winner = numberedGifts[turn];
            int player = turnOrder[turn];
            typeof(MainWindow).GetField("power", Private).SetValue(window, turn % 2 == 0 ? .64 : .93);
            Call(window, "LaunchIfCharged");
            Require(((TextBlock)window.FindName("StageLabel")).Text.StartsWith($"{player}번 참가자 진행 중"), "Correct registered participant launches.");
            var result = (FrameworkElement)window.FindName("ResultCard");
            for (int frame = 0; frame < 1850 && result.Visibility != Visibility.Visible; frame++)
                RenderFrame();

            Require(result.Visibility == Visibility.Visible, "The rendering loop publishes the gift after the ball drains.");
            Require(((TextBlock)window.FindName("ResultNumber")).Text == winner.ToString(), "Correct gift displayed.");
            Require(((TextBlock)window.FindName("ResultCaption")).Text.StartsWith($"{player}번 참가자"), "The result identifies the player.");
            Require(((TextBlock)window.FindName("HistoryCount")).Text == $"{turn + 1} / 4", "History updated.");
            if (turn == 0)
                Render(root, 1200, 780, "result.png");

            Call(window, "AdvanceRound", null, null);
            Require(result.Visibility == Visibility.Collapsed, "Next player or close dismisses result.");
        }
        Require(((TextBlock)window.FindName("StageLabel")).Text == "선물 교환 완료", "Session ends after the fourth player.");
        var history = ((ItemsControl)window.FindName("HistoryItems")).ItemsSource.Cast<string>().ToArray();
        Require(history.SequenceEqual(new[] { "3번 → 14번", "1번 → 12번", "4번 → 17번", "2번 → 19번" }), "Turn-to-gift history.");

        window.Close();
        Console.WriteLine("WPF settings, charged launch, winner dialog, history and next ball passed. Three render captures written.");
    }

    private static object Call(MainWindow window, string method, params object[] args)
        => typeof(MainWindow).GetMethod(method, Private).Invoke(window, args);

    private static void Render(FrameworkElement root, int width, int height, string name)
    {
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using (var stream = File.Create(Path.Combine(@"E:\roulette\work", name)))
            encoder.Save(stream);
    }

    private static void Require(bool pass, string message)
    {
        if (!pass)
            throw new InvalidOperationException(message);
    }
}













