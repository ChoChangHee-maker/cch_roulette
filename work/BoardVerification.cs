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

internal static class BoardVerification
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Assembly Product = typeof(DrawSession).Assembly;
    private static readonly Type BoardType = Product.GetType("GiftPinball.BoardLayout", true);
    private static readonly Type GameType = Product.GetType("GiftPinball.PinballGame", true);
    private static readonly Type VectorType = Product.GetType("GiftPinball.V2", true);
    private static readonly MethodInfo Tick = GameType.GetMethod("Step");
    private static readonly object[] TickArgs = { 1.0 / 240 };
    private static readonly PropertyInfo Position = GameType.GetProperty("Position");
    private static readonly PropertyInfo State = GameType.GetProperty("State");
    private static readonly FieldInfo Motion = GameType.GetField("velocity", Private);
    private static readonly PropertyInfo Captured = GameType.GetProperty("CapturedGift");

    [STAThread]
    private static int Main()
    {
        try
        {
            VerifyLayouts();
            VerifyChoices();
            VerifyPhysicalRouting();
            VerifyMagnet();
            VerifyUnstick();
            VerifyWindow();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static object Board(int participants, int placement = 37, int devices = 127)
        => Activator.CreateInstance(BoardType, Enumerable.Range(1, participants), placement, devices);

    private static object Game(object board, int seed)
        => Activator.CreateInstance(GameType, new Random(seed), board);

    private static int[] Numbers(object board) => (int[])BoardType.GetProperty("Numbers").GetValue(board);
    private static Array Devices(object board, string name) => (Array)BoardType.GetProperty(name).GetValue(board);
    private static string Phase(object game) => State.GetValue(game).ToString();
    private static double X(object v) => (double)VectorType.GetProperty("X").GetValue(v);
    private static double Depth(object v) => (double)VectorType.GetProperty("Depth").GetValue(v);
    private static object Vector(double x, double depth) => Activator.CreateInstance(VectorType, x, depth);
    private static object Cup(object board, int index) => BoardType.GetMethod("Cup").Invoke(board, new object[] { index });
    private static void Restrict(object game, params int[] numbers) => GameType.GetMethod("ConfigureTurn").Invoke(game, new object[] { numbers });
    private static void Launch(object game, double power) => GameType.GetMethod("Launch").Invoke(game, new object[] { power });

    private static void VerifyLayouts()
    {
        double previousWidth = 0;
        foreach (int count in new[] { 1, 4, 10, 24, 999 })
        {
            var board = Board(count);
            Require(Numbers(board).OrderBy(x => x).SequenceEqual(Enumerable.Range(1, count)), "Exactly one hole per registered gift.");
            double width = (double)BoardType.GetProperty("Separator").GetValue(board) - (double)BoardType.GetProperty("Left").GetValue(board);
            Require(width > previousWidth || count == 4, "More participants widen the field.");
            previousWidth = width;
            Require(Devices(board, "Rails").Length > 0 && Devices(board, "Bumpers").Length > 0 &&
                    Devices(board, "BoostPads").Length > 0 && Devices(board, "Rotors").Length > 0 &&
                    Devices(board, "Slingshots").Length > 0, "Device types are represented.");
        }

        var densities = new List<int>();
        for (int seed = 0; seed < 150; seed++)
        {
            var board = Board(4, seed, seed);
            var shuffled = Board(4, seed, seed + 1);
            densities.Add(2 + new[] { "Rails", "Bumpers", "BoostPads", "Rotors", "Slingshots", "Magnets" }.Sum(kind => Devices(board, kind).Length));
            Require(Numbers(board).SequenceEqual(Numbers(shuffled)), "Device shuffle keeps numbered lanes.");
            var first = ((Array)Devices(board, "Rails").GetValue(0)).GetValue(0);
            var second = ((Array)Devices(shuffled, "Rails").GetValue(0)).GetValue(0);
            Require(Math.Abs(X(first) - X(second)) + Math.Abs(Depth(first) - Depth(second)) > .0001, "Device shuffle actually moves the layout.");
        }
        Require(!Numbers(Board(8)).SequenceEqual(Enumerable.Range(1, 8)), "Lane sequence is shuffled.");
        var wide = Board(4);
        double width4 = (double)BoardType.GetProperty("Separator").GetValue(wide) - (double)BoardType.GetProperty("Left").GetValue(wide);
        Require(width4 > 20.6 && densities.Min() >= 48, "The four-player field is more than twice as wide and has dense layouts.");
        Console.WriteLine($"Four-player field width {width4:F2}, device pieces {densities.Min()}–{densities.Max()} (mean {densities.Average():F1}) across 150 arrangements.");
    }

    private static void VerifyChoices()
    {
        for (int seed = 0; seed < 1500; seed++)
        {
            var session = new DrawSession { Participants = 4, PrizeCount = 4, PlayerNumbers = new List<int> { 3, 1, 4, 2 } };
            var random = new Random(seed);
            for (int turn = 0; turn < 4; turn++)
            {
                var safe = session.EligibleGifts().ToArray();
                Require(safe.Length > 0 && !safe.Contains(session.PlayerAt(turn)), "Every turn excludes the player's own gift.");
                session.ClaimGift(safe[random.Next(safe.Length)]);
            }
            Require(session.Complete && session.Drawn.Distinct().Count() == 4, "All four get distinct gifts.");
        }

        var twoLeft = new DrawSession { Participants = 4, PrizeCount = 4, Drawn = new List<int> { 2, 1 } };
        Require(twoLeft.EligibleGifts().SequenceEqual(new[] { 4 }), "Reserve a winner for the last player.");
        twoLeft.ClaimGift(4);
        Require(twoLeft.EligibleGifts().SequenceEqual(new[] { 3 }), "Only the final safe gift remains.");
        var impossible = new DrawSession { Participants = 4, PrizeCount = 4, Drawn = new List<int> { 2, 3, 1 } };
        Require(impossible.IsValid() && !impossible.CanDraw, "Legacy blocked histories stay readable.");
        Console.WriteLine("1,500 four-player assignments complete without self-matches or duplicates.");
    }

    private static void PlaceAbove(object game, object board, int number, double depth)
    {
        double x = X(Cup(board, Array.IndexOf(Numbers(board), number)));
        State.SetValue(game, Enum.Parse(State.PropertyType, "Playing"));
        Position.SetValue(game, Vector(x, depth));
        Motion.SetValue(game, Vector(0, -9));
    }

    private static void VerifyPhysicalRouting()
    {
        var board = Board(4);
        var game = Game(board, 17);
        Restrict(game, 2, 3, 4);
        PlaceAbove(game, board, 3, 3.28);
        Run(game, 6);
        Require((int?)Captured.GetValue(game) == 3, "The physical #3 lane returns gift #3.");

        GameType.GetMethod("Reset").Invoke(game, null);
        Restrict(game, 1, 4);
        PlaceAbove(game, board, 3, 3.28);
        for (int tick = 0; tick < 150 && Phase(game) != "Warping"; tick++)
            Tick.Invoke(game, TickArgs);
        Require(Phase(game) == "Warping" && Captured.GetValue(game) == null, "A closed lane uses the large return wormhole.");
        Run(game, 38);
        int? afterReturn = (int?)Captured.GetValue(game);
        Require(afterReturn == 1 || afterReturn == 4, "Re-entering ends in a still-eligible physical hole.");

        GameType.GetMethod("Reset").Invoke(game, null);
        Restrict(game, 4);
        Launch(game, .29);
        Run(game, 8);
        Require(Captured.GetValue(game) == null && Phase(game) == "Ready", "A weak shot returns without choosing a hole.");

        double[] charges = { .48, .56, .66, .78, .89, .99 };
        int natural = 0, returns = 0, shots = 0;
        int widestSpread = 0;
        var captureLanes = new int[4];
        for (int course = 0; course < 12; course++)
        {
            var layout = Board(4, 17 + course, 100 + course * 9);
            var numbers = new HashSet<int>();
            for (int index = 0; index < 30; index++)
            {
                var ball = Game(layout, course * 791 + index);
                Restrict(ball, 1, 2, 3, 4);
                Launch(ball, charges[index % charges.Length]);
                Run(ball, 60);
                int? gift = (int?)Captured.GetValue(ball);
                Require(Phase(ball) == "Finished" && gift.HasValue, "A launched ball settles in a numbered hole.");
                shots++;
                captureLanes[Array.IndexOf(Numbers(layout), gift.Value)]++;
                numbers.Add(gift.Value);
                if ((int)GameType.GetField("returnCount", Private).GetValue(ball) == 0) natural++;
                else returns++;
            }
            widestSpread = Math.Max(widestSpread, numbers.Count);
        }
        Require(captureLanes.All(count => count > 12) && widestSpread == 4, "The four prize lanes are reachable via varied routes.");
        Console.WriteLine($"360 physical launches; lane totals [{string.Join(", ", captureLanes)}], {natural} natural captures and {returns} recovered by wormholes. All four lane outcomes reached.");
    }

    private static void Run(object game, double seconds)
    {
        for (int index = 0; index < seconds * 240 && Phase(game) != "Finished" && Phase(game) != "Ready"; index++)
            Tick.Invoke(game, TickArgs);
    }

    private static void VerifyMagnet()
    {
        var board = Board(4, 12, 22);
        var game = Game(board, 211);
        var magnets = Devices(board, "Magnets");
        Require(magnets.Length > 0, "Magnetic deflectors are included.");
        object center = magnets.GetValue(0);
        State.SetValue(game, Enum.Parse(State.PropertyType, "Playing"));
        Position.SetValue(game, center);
        Motion.SetValue(game, Vector(0, -8));
        Tick.Invoke(game, TickArgs);
        Require(Math.Abs(X(Motion.GetValue(game))) > 1.8 &&
                (double)GameType.GetField("deflectTime", Private).GetValue(game) > .1,
                "A magnetic device redirects a passing ball.");
        Console.WriteLine("Magnet collision and directional force passed.");
    }
    private static void VerifyUnstick()
    {
        var board = Board(4, 16, 132);
        var ball = Game(board, 31);
        Type capsule = Product.GetType("GiftPinball.Capsule", true);
        Type surface = Product.GetType("GiftPinball.Surface", true);
        Type kind = Product.GetType("GiftPinball.ContactKind", true);
        object rail = surface.GetField("Rail").GetValue(null);
        double wall = (double)BoardType.GetProperty("Separator").GetValue(board);
        Array blockers = Array.CreateInstance(capsule, 3);
        object Block(double x, double d, double x2, double d2, string role)
            => Activator.CreateInstance(capsule, Vector(x, d), Vector(x2, d2), .127, rail, Enum.Parse(kind, role), -1);
        blockers.SetValue(Block(wall - 8, 8, wall, 8, "Rail"), 0);
        blockers.SetValue(Block(wall - 8, 8.79, wall, 8.79, "Rail"), 1);
        blockers.SetValue(Block(wall, 4, wall, 15, "ChannelWall"), 2);

        void KeepOnly(object game, Array shapes)
        {
            GameType.GetField("colliders", Private).SetValue(game, shapes);
            GameType.GetProperty("RotorAngles").SetValue(game, Array.Empty<double>());
            GameType.GetField("wormholeUsed", Private).SetValue(game, true);
            foreach (string field in new[] { "usedPads", "usedMagnets" })
            {
                bool[] used = (bool[])GameType.GetField(field, Private).GetValue(game);
                for (int i = 0; i < used.Length; i++)
                    used[i] = true;
            }
        }

        KeepOnly(ball, blockers);
        State.SetValue(ball, Enum.Parse(State.PropertyType, "Playing"));
        Position.SetValue(ball, Vector(wall - .50, 8.34));
        Motion.SetValue(ball, Vector(0, 0));

        int Rescues(object game) => (int)GameType.GetField("unstickCount", Private).GetValue(game);
        for (int tick = 0; tick < 216; tick++)
            Tick.Invoke(ball, TickArgs);
        Require(Rescues(ball) == 0 && Depth(Position.GetValue(ball)) < 8.4, "A brief pause leaves the ball in place.");

        double apex = 0;
        for (int tick = 0; tick < 230; tick++)
        {
            Tick.Invoke(ball, TickArgs);
            apex = Math.Max(apex, (double)GameType.GetProperty("BallHeight").GetValue(ball));
        }
        object escaped = Position.GetValue(ball);
        Require(Rescues(ball) == 1 && apex > 1.0 && Depth(escaped) > 10.4,
            "Ball lifts over the top rail and travels upward beyond the pocket.");
        Require(X(escaped) < wall - .16 && Phase(ball) == "Playing" && Captured.GetValue(ball) == null,
            "Rescue stays inside the stage and does not assign a gift.");
        Run(ball, 45);
        Require(Phase(ball) == "Finished" && Captured.GetValue(ball) != null, "Play continues until the ball reaches a numbered hole.");

        var rolling = Game(board, 32);
        KeepOnly(rolling, Array.CreateInstance(capsule, 0));
        State.SetValue(rolling, Enum.Parse(State.PropertyType, "Playing"));
        Position.SetValue(rolling, Vector(0, 18));
        Motion.SetValue(rolling, Vector(0, -.45));
        for (int tick = 0; tick < 300; tick++)
            Tick.Invoke(rolling, TickArgs);
        Require(Rescues(rolling) == 0 && Depth(Position.GetValue(rolling)) < 14, "A slowly moving ball is not mistaken for a jam.");

        var weak = Game(board, 33);
        Launch(weak, .26);
        Run(weak, 10);
        Require(Phase(weak) == "Ready" && Rescues(weak) == 0 && Captured.GetValue(weak) == null,
            "Weak shots on the plunger never trigger the anti-jam launch.");
        Console.WriteLine("Wall-and-rail jam releases upward over a second rail; free rolls and weak launches do not trigger assistance.");
    }

    private static void VerifyWindow()
    {
        var app = new App();
        app.InitializeComponent();
        Type storeType = Product.GetType("GiftPinball.SessionStore", true);
        string testPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Guid.NewGuid().ToString("N"));
        object store = Activator.CreateInstance(storeType, testPath);
        var session = new DrawSession { Participants = 4, PrizeCount = 4, BoardSeed = 24, DeviceSeed = 38 };
        storeType.GetMethod("Save").Invoke(store, new[] { (object)session });
        var window = (MainWindow)typeof(MainWindow).GetConstructors(Private).Single().Invoke(new[] { store });
        Require(window.Title == "디집어지는 개발관리부 선물교환식" && window.FontFamily.Source == "Gungsuh", "Event styling is intact.");
        var root = (FrameworkElement)window.Content;

        var game = typeof(MainWindow).GetField("game", Private).GetValue(window);
        PropertyInfo boardInfo = GameType.GetProperty("Board");
        object firstBoard = boardInfo.GetValue(game);
        Call(window, "RepositionDevices", null, null);
        object secondBoard = boardInfo.GetValue(game);
        Require(firstBoard != secondBoard && Numbers(firstBoard).SequenceEqual(Numbers(secondBoard)), "Reposition retains pocket order.");
        var persisted = (DrawSession)storeType.GetMethod("Load").Invoke(store, null);
        Require(persisted.DeviceSeed != 38 && persisted.BoardSeed == 24 && persisted.Drawn.Count == 0, "Only device arrangement is saved when repositioned.");

        Call(window, "ToggleAudio", null, null);
        typeof(MainWindow).GetField("power", Private).SetValue(window, .88);
        Call(window, "LaunchIfCharged");
        var result = (FrameworkElement)window.FindName("ResultCard");
        var frameConstructor = typeof(RenderingEventArgs).GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, new[] { typeof(TimeSpan) }, null);
        for (int frame = 1; frame < 3200 && result.Visibility != Visibility.Visible; frame++)
        {
            Call(window, "AdvanceSimulation", 1.0 / 60);
            Call(window, "RenderFrame", null, frameConstructor.Invoke(new object[] { TimeSpan.FromSeconds(frame / 60.0) }));
        }
        Require(result.Visibility == Visibility.Visible, "The window publishes the captured lane.");
        int gift = int.Parse(((TextBlock)window.FindName("ResultNumber")).Text);
        Require(gift != 1 && (int?)Captured.GetValue(game) == gift, "The visible result is the physical hole number.");
        var saved = (DrawSession)storeType.GetMethod("Load").Invoke(store, null);
        Require(saved.Drawn.SequenceEqual(new[] { gift }), "The captured result closes precisely one persisted hole.");
        Call(window, "AdvanceRound", null, null);
        Require(((ItemsControl)window.FindName("HistoryItems")).ItemsSource.Cast<string>().Single() == $"1번 → {gift}번",
            "The turn history matches the captured hole.");
        Call(window, "RepositionDevices", null, null);
        var reshuffled = (DrawSession)storeType.GetMethod("Load").Invoke(store, null);
        Require(reshuffled.Drawn.SequenceEqual(new[] { gift }), "Shuffling mid-session retains the closed hole.");
        Render(root, 1200, 780, "pockets.png");
        Render(root, 810, 580, "pockets-compact.png");
        window.Close();
        Console.WriteLine("WPF shows the numbered hole result, closes exactly that hole and keeps closures across device reshuffles.");
    }

    private static object Call(MainWindow window, string method, params object[] args)
        => typeof(MainWindow).GetMethod(method, Private).Invoke(window, args);

    private static void Render(FrameworkElement root, int width, int height, string file)
    {
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var image = File.Create(Path.Combine(@"E:\roulette\work", file)))
            png.Save(image);
    }

    private static void Require(bool condition, string text)
    {
        if (!condition)
            throw new InvalidOperationException(text);
    }
}


