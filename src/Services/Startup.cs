using System.Windows.Threading;
using Notch.UI;

namespace Notch.Services
{
    /// <summary>Background services started with the app.</summary>
    static class Startup
    {
        public static void Run(NotchWindow window, Dispatcher dispatcher)
        {
            Media.Start(dispatcher);          // now playing: events plus a check every 4 s
            Reminders.Start(window, dispatcher); // due-reminder check, every 30 s
            ClockService.Start(window, dispatcher);     // timer and alarm (no timer at all while neither is set)
        }
    }
}
