using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using GiftPinball;

internal static class LiveVerification
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static int Run()
    {
        var app = new App();
        app.InitializeComponent();
        var storeType = typeof(DrawSession).Assembly.GetType("GiftPinball.SessionStore", true);
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Guid.NewGuid().ToString("N"));
        object store = Activator.CreateInstance(storeType, folder);
        var config = new DrawSession { Participants = 2, PrizeCount = 2, PlayerNumbers = new List<int> { 3, 1 } };
        config.Preset.AddRange(new[] { 1, 3 });
        storeType.GetMethod("Save").Invoke(store, new object[] { config });
        var window = (MainWindow)typeof(MainWindow).GetConstructors(Private).Single().Invoke(new[] { store });
        window.Title = "선물 핀볼 — 성능 확인";
        var card = (FrameworkElement)window.FindName("ResultCard");
        var result = (System.Windows.Controls.TextBlock)window.FindName("ResultNumber");
        var viewport = (System.Windows.Controls.Viewport3D)window.FindName("TableView");
        var samples = new List<double>();
        var sw = Stopwatch.StartNew();
        TimeSpan? stamp = null;
        bool showing = false;
        bool gradeEnabled = false;
        var winners = new List<string>();
        var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(75) };
        watchdog.Tick += (sender, args) => window.Close();

        void Launch(double power)
        {
            stamp = null;
            showing = false;
            typeof(MainWindow).GetField("power", Private).SetValue(window, power);
            typeof(MainWindow).GetMethod("LaunchIfCharged", Private).Invoke(window, null);
        }

        void OnFrame(object sender, EventArgs args)
        {
            if (card.Visibility == Visibility.Visible)
            {
                if (showing)
                    return;

                showing = true;
                winners.Add(result.Text);
                window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (winners.Count >= 2)
                    {
                        gradeEnabled = viewport.Effect != null;
                        window.Close();
                    }
                    else
                    {
                        typeof(MainWindow).GetMethod("AdvanceRound", Private).Invoke(window, new object[] { null, null });
                        Launch(.94);
                    }
                }));
                return;
            }
            if (showing)
                return;

            var frame = (RenderingEventArgs)args;
            if (stamp.HasValue)
            {
                double delta = (frame.RenderingTime - stamp.Value).TotalMilliseconds;
                if (delta > .01)
                    samples.Add(delta);
            }
            stamp = frame.RenderingTime;
        }

        window.Loaded += (sender, args) =>
        {
            watchdog.Start();
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                Console.WriteLine($"WPF graphics tier {RenderCapability.Tier >> 16}, GPU grade at launch: {viewport.Effect != null}");
                Launch(.68);
                CompositionTarget.Rendering += OnFrame;
            }), DispatcherPriority.ApplicationIdle);
        };

        window.Closed += (sender, args) =>
        {
            watchdog.Stop();
            CompositionTarget.Rendering -= OnFrame;
            Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
        };
        window.Show();
        Dispatcher.Run();

        samples.Sort();
        if (samples.Count < 40 || !winners.SequenceEqual(new[] { "1", "3" }))
        {
            Console.Error.WriteLine($"Live test incomplete. winners={string.Join(",", winners)} samples={samples.Count} {sw.Elapsed.TotalSeconds:F1}s");
            return 1;
        }

        Console.WriteLine($"Live WPF: {samples.Count} intervals, median {samples[samples.Count / 2]:F2} ms, P95 {samples[(int)(samples.Count * .95)]:F2} ms, long frames {samples.Count(ms => ms > 30)}, grade at finish: {gradeEnabled}");
        Console.WriteLine($"Both live rounds settled and persisted: {string.Join(",", winners)}");
        return 0;
    }
}


