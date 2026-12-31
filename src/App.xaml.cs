using System;
using System.IO;
using System.Threading;
using System.Windows;

namespace GiftPinball
{
    public partial class App : Application
    {
        private Mutex instance;
        private bool ownsInstance;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            bool verification = Array.IndexOf(e.Args, "--verify") >= 0;
            if (!verification)
            {
                instance = new Mutex(true, @"Local\GiftPinball.Session", out ownsInstance);
                if (!ownsInstance)
                {
                    MessageBox.Show("이미 열려 있는 선물 핀볼 창을 사용하세요.", "선물 핀볼",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    Shutdown();
                    return;
                }
            }

            string storage = verification
                ? Path.Combine(Path.GetTempPath(), "GiftPinball-verify", Guid.NewGuid().ToString("N"))
                : SessionStore.DefaultFolder;
            var window = new MainWindow(new SessionStore(storage));
            MainWindow = window;
            window.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (ownsInstance)
                instance.ReleaseMutex();
            instance?.Dispose();
            base.OnExit(e);
        }
    }
}
