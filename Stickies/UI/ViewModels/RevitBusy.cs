using System;
using System.Windows.Threading;

namespace Stickies.UI.ViewModels
{
    /// <summary>
    /// Revit does nothing for an add-in while one of its own tools runs: the request waits until the user leaves the tool.
    /// Without a word that looks as if the click had been lost, so after a moment the user is told.
    /// </summary>
    public static class RevitBusy
    {
        /// <summary>How long Revit may take to answer first.</summary>
        public static TimeSpan After { get; set; } = TimeSpan.FromSeconds(1.5);

        public static DispatcherTimer Watch(Action tell)
        {
            var timer = new DispatcherTimer { Interval = After };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                tell();
            };
            timer.Start();
            return timer;
        }
    }
}
