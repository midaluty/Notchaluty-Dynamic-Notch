using System.Windows;
using Notch.UI.Tabs;

namespace Notch.UI
{
    /// <summary>
    /// One tab of the expanded panel. A tab supplies a title (tooltip), an icon glyph and its
    /// content; the panel adds the round tab button and switches between tabs.
    /// To add a tab: subclass this in src\UI\Tabs and add it to TabList.Create().
    /// </summary>
    public abstract class PanelTab
    {
        public abstract string Title { get; }

        /// <summary>A glyph from the Windows icon font (see Ui.G* constants).</summary>
        public abstract string Glyph { get; }

        /// <summary>Optional filled 24x24 icon (see Ui.Tab*); used instead of the glyph when set.</summary>
        public virtual System.Windows.Media.Geometry Icon { get { return null; } }

        /// <summary>Builds the tab's content; called once, the first time the tab is shown.</summary>
        public abstract FrameworkElement Build();

        /// <summary>Panel width this tab would like (device-independent pixels); 0 = the standard width.</summary>
        public virtual double PreferredWidth { get { return 0; } }

        /// <summary>
        /// The widest this tab can ever ask for (e.g. the Music tab with its lyrics open), so the
        /// window is made wide enough up front. Defaults to PreferredWidth.
        /// </summary>
        public virtual double MaxPreferredWidth { get { return PreferredWidth; } }

        /// <summary>The tab became visible: start any refresh timers / read current values.</summary>
        public virtual void OnShown() { }

        /// <summary>The tab or panel was hidden: stop timers so the app is idle again.</summary>
        public virtual void OnHidden() { }

        /// <summary>
        /// False for tabs with nothing worth keeping between uses: after the panel closes, the notch
        /// drops their content (Release) to save memory and rebuilds it next time (Build).
        /// Tabs with state you'd notice losing (a half-written note, the chosen calendar day) keep it.
        /// </summary>
        public virtual bool KeepWhenClosed { get { return true; } }

        /// <summary>Called before a releasable tab's content is dropped: unhook anything that refers to it.</summary>
        public virtual void Release() { }

        /// <summary>The window, for tabs that need to show a message or close the panel.</summary>
        public NotchWindow Host;
    }

    static class TabList
    {
        /// <summary>The panel's tabs, left to right.</summary>
        public static PanelTab[] Create()
        {
            return new PanelTab[]
            {
                new HomeTab(),
                new ControlCenterTab(),
                new MusicTab(),
                new AppsTab(),
                new CalendarTab(),
                new ClockTab(),
                new NotesTab(),
                new FilesTab(),
                new StatsTab(),
                // new MyTab(),
            };
        }
    }
}
