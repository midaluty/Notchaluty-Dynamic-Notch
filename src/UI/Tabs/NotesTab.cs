using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Notch.Services;

namespace Notch.UI.Tabs
{
    /// <summary>
    /// Quick Markdown notes saved into the "Notch Notes" Obsidian vault (see Services\NotesVault).
    ///
    ///   [+]  New note                                   [✓]
    ///        • Not saved
    ///   ┌────────────────────────────────────────────────┐
    ///   │ Start typing…                                  │
    ///   └────────────────────────────────────────────────┘
    ///   Recent: note one · note two · note three     Open in Obsidian
    ///
    /// + starts a new note (asks for a second press if there are unsaved changes). ✓ (or Ctrl+S)
    /// saves. Unsaved text survives switching tabs, closing the panel and restarting Notch.
    /// </summary>
    public sealed class NotesTab : PanelTab
    {
        public override string Title { get { return "Notes"; } }
        public override string Glyph { get { return ""; } }
        public override Geometry Icon { get { return Ui.TabNotes; } }

        static readonly Brush Unsaved = Ui.Frozen(Color.FromArgb(255, 255, 196, 92));   // amber
        static readonly Brush Amber = Ui.Frozen(Color.FromRgb(0xEE, 0xAC, 0x01));
        static readonly Brush AmberHover = Ui.Frozen(Color.FromRgb(0xFF, 0xBE, 0x1A));
        
        TextBox editor;
        TextBlock placeholder, noteTitle, statusText;
        Border statusDot;
        Pressable saveButton, newButton;
        TextBlock saveGlyph;
        StackPanel recentRow;
        string currentFile;      // the note's file once saved (later saves update it)
        string savedText = "";   // the text as last saved or opened
        bool confirmDiscard;
        readonly DispatcherTimer draftTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        readonly DispatcherTimer confirmTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };

        bool Dirty { get { return editor != null && editor.Text != savedText; } }

        public override FrameworkElement Build()
        {
            StackPanel root = new StackPanel();

            // ---- [+]  title / status  [✓]
            Grid top = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            newButton = new Pressable { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Child = Ui.Glyph(Ui.GAdd, 14, Ui.Text), ToolTip = "New note" };
            newButton.SetColors(Amber, AmberHover);
            ((TextBlock)newButton.Child).FontWeight = FontWeights.Bold;
            newButton.Click += delegate { NewNote(); };
            top.Children.Add(newButton);

            StackPanel titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
            noteTitle = Ui.Label("New note", 14, Ui.Text, FontWeights.Bold);
            titles.Children.Add(noteTitle);
            StackPanel status = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            statusDot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 6, 0) };
            status.Children.Add(statusDot);
            statusText = Ui.Label("", 11.5, Ui.TextSecondary);
            status.Children.Add(statusText);
            titles.Children.Add(status);
            Grid.SetColumn(titles, 1);
            top.Children.Add(titles);

            saveGlyph = Ui.Glyph(Ui.GCheck, 15, Ui.Text);
            saveGlyph.FontWeight = FontWeights.Bold;
            saveButton = new Pressable { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Child = saveGlyph, ToolTip = "Save to your notes folder (Ctrl+S)" };
            saveButton.SetColors(Amber, AmberHover);
            saveButton.Click += delegate { SaveNote(); };
            Grid.SetColumn(saveButton, 3);
            top.Children.Add(saveButton);

            // Open in Obsidian: a small icon beside ✓.
            TextBlock openGlyph = Ui.Glyph("\uE8A7", 14, Ui.TextSecondary);
            Pressable obsidian = new Pressable { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Margin = new Thickness(0, 0, 4, 0), Child = openGlyph, ToolTip = "Open in Obsidian (this note, or the notes folder). Opens Explorer if Obsidian isn't installed", Plain = true };
            obsidian.SetColors(Brushes.Transparent, Brushes.Transparent);
            obsidian.MouseEnter += delegate { openGlyph.Foreground = Ui.Text; };
            obsidian.MouseLeave += delegate { openGlyph.Foreground = Ui.TextSecondary; };
            obsidian.Click += delegate
            {
                if (Host != null) Host.ClosePanel();
                NotesVault.TryEnsure();
                NotesVault.OpenInObsidian(currentFile ?? NotesVault.Folder);
            };
            Grid.SetColumn(obsidian, 2);
            top.Children.Add(obsidian);
            root.Children.Add(top);

            // ---- the editor
            editor = new TextBox
            {
                Height = 168,
                AcceptsReturn = true,
                AcceptsTab = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                Background = Brushes.Transparent,
                Foreground = Ui.Text,
                CaretBrush = Ui.Text,
                SelectionBrush = Ui.TextSecondary,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 9, 10, 9),
                FontFamily = Ui.TextFont,
                FontSize = 13.5
            };
            Grid editorHost = new Grid();
            editorHost.Children.Add(editor);
            placeholder = Ui.Label("Start typing… (Markdown works)", 13.5, Ui.TextFaint);
            placeholder.VerticalAlignment = VerticalAlignment.Top;
            placeholder.Margin = new Thickness(13, 10, 12, 0);
            placeholder.IsHitTestVisible = false;
            editorHost.Children.Add(placeholder);
            root.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = Ui.Control, Child = editorHost, ClipToBounds = true });

            editor.TextChanged += delegate
            {
                placeholder.Visibility = editor.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                confirmDiscard = false;
                UpdateStatus(null);
                draftTimer.Stop();
                draftTimer.Start();
            };
            editor.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.S && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { SaveNote(); e.Handled = true; }
            };
            draftTimer.Tick += delegate { draftTimer.Stop(); KeepDraft(); };
            confirmTimer.Tick += delegate { confirmTimer.Stop(); confirmDiscard = false; UpdateStatus(null); };

            // ---- recent notes (click to reopen)
            recentRow = new StackPanel { Orientation = Orientation.Horizontal, ClipToBounds = true, Margin = new Thickness(0, 10, 0, 0) };
            root.Children.Add(recentRow);

            // Restore anything left unsaved last time (closed panel, restarted Notch).
            string draft, draftFile;
            if (NotesVault.LoadDraft(out draft, out draftFile))
            {
                currentFile = draftFile;
                savedText = draftFile != null ? SafeRead(draftFile) : "";
                editor.Text = draft;
                UpdateStatus(null);
            }
            else UpdateStatus(null);
            NotesVault.TryEnsure();          // create the notes folder if it's missing
            RefreshRecent();
            NotesVault.Changed += delegate { NotesVault.TryEnsure(); RefreshRecent(); };

            // Clipboard on the left third, the note on the right two thirds.
            Grid split = new Grid();
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            split.Children.Add(BuildClipboard());
            Grid.SetColumn(root, 2);
            split.Children.Add(root);
            return split;
        }

        // ---------------------------------------------------------------- clipboard

        StackPanel clipList;

        FrameworkElement BuildClipboard()
        {
            DockPanel col = new DockPanel();
            Grid head = new Grid { Height = 34, Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(head, Dock.Top);
            TextBlock title = Ui.Label("Clipboard", 14, Ui.Text, FontWeights.Bold);
            title.Margin = new Thickness(2, 0, 0, 0);
            head.Children.Add(title);
            Pressable clear = new Pressable { Height = 24, CornerRadius = new CornerRadius(12), Padding = new Thickness(9, 0, 9, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Child = Ui.Label("Clear", 11.5, Ui.TextSecondary, FontWeights.Bold), ToolTip = "Clear everything that isn't pinned (only pins are saved to disk)" };
            clear.SetColors(Brushes.Transparent, Ui.Control);
            clear.Click += delegate { ClipboardHistory.Clear(); };
            head.Children.Add(clear);
            col.Children.Add(head);

            clipList = new StackPanel();
            ScrollViewer scroll = new ScrollViewer { Content = clipList, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Height = 214 };
            col.Children.Add(scroll);
            ClipboardHistory.Changed += delegate { RefreshClipboard(); };
            RefreshClipboard();
            return col;
        }

        void RefreshClipboard()
        {
            if (clipList == null) return;
            clipList.Children.Clear();
            if (ClipboardHistory.Items.Count == 0)
            {
                TextBlock none = Ui.Label("Things you copy appear here", 12, Ui.TextFaint);
                none.TextWrapping = TextWrapping.Wrap;
                none.TextTrimming = TextTrimming.None;
                none.Margin = new Thickness(2, 2, 0, 0);
                clipList.Children.Add(none);
                return;
            }
            foreach (ClipboardHistory.Entry e in ClipboardHistory.Items) clipList.Children.Add(ClipRow(e));
        }

        /// <summary>One copied item: click to copy it again; the arrow puts it into the note.</summary>
        FrameworkElement ClipRow(ClipboardHistory.Entry e)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            FrameworkElement content;
            if (e.Kind == ClipboardHistory.Kind.Image && e.Image != null)
            {
                StackPanel p = new StackPanel { Orientation = Orientation.Horizontal };
                p.Children.Add(new Border { Width = 34, Height = 26, CornerRadius = new CornerRadius(5), Background = new ImageBrush(e.Image) { Stretch = Stretch.UniformToFill }, Margin = new Thickness(0, 0, 8, 0) });
                p.Children.Add(Ui.Label(e.ImageWidth + " × " + e.ImageHeight, 12, Ui.TextSecondary));
                content = p;
            }
            else
            {
                string shown = e.Kind == ClipboardHistory.Kind.Files
                    ? string.Join(", ", Array.ConvertAll(e.Text.Split('\n'), f => Path.GetFileName(f)))
                    : e.Text.Trim().Replace("\r", "").Replace('\n', ' ').Replace('\t', ' ');
                TextBlock t = Ui.Label(shown, 12, Ui.Text);
                t.TextWrapping = TextWrapping.Wrap;
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                t.MaxHeight = 32; // two lines
                if (e.Kind == ClipboardHistory.Kind.Files)
                {
                    StackPanel p = new StackPanel { Orientation = Orientation.Horizontal };
                    TextBlock icon = Ui.Glyph("\uE8A5", 11, Ui.TextSecondary);
                    icon.Margin = new Thickness(0, 1, 6, 0);
                    icon.VerticalAlignment = VerticalAlignment.Top;
                    p.Children.Add(icon);
                    p.Children.Add(t);
                    content = p;
                }
                else content = t;
            }
            g.Children.Add(content);

            Pressable row = new Pressable { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 6, 4, 6), Margin = new Thickness(0, 0, 0, 4), Child = g };
            row.SetColors(Ui.Frozen(Color.FromArgb(14, 255, 255, 255)), Ui.Control);
            string full = e.Kind == ClipboardHistory.Kind.Image ? "Picture (only a preview is kept)" : e.Text.Length > 400 ? e.Text.Substring(0, 400) + "…" : e.Text;
            row.ToolTip = full + "\n\nClick to copy again" + (e.Pinned ? "\nPinned: kept at the top and between restarts" : "");
            if (e.Pinned) row.SetColors(Ui.Frozen(Color.FromArgb(30, 255, 255, 255)), Ui.ControlHover);
            row.Click += delegate { ClipboardHistory.CopyBack(e); };

            if (e.Kind != ClipboardHistory.Kind.Image)
            {
                // Put it into the note at the cursor.
                TextBlock arrow = Ui.Glyph("\uE72A", 11, Ui.TextSecondary);
                Pressable insert = new Pressable { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Child = arrow, VerticalAlignment = VerticalAlignment.Top, ToolTip = "Add to the note", Margin = new Thickness(4, -2, 0, 0) };
                insert.SetColors(Brushes.Transparent, Ui.ControlHover);
                insert.Click += delegate { InsertIntoNote(e); };
                // Pin: keeps it at the top, and between restarts.
                ClipboardHistory.Entry entry = e;
                TextBlock pinIcon = Ui.Glyph(e.Pinned ? "\uE77A" : "\uE718", 11, e.Pinned ? Ui.Text : Ui.TextSecondary);
                Pressable pin = new Pressable { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Child = pinIcon, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, -2, 0, 0) };
                pin.ToolTip = e.Pinned ? "Unpin" : ClipboardHistory.CanPin ? "Pin: keep it at the top, and after restarts (saved to disk)" : "Up to 10 pins: unpin one first";
                pin.SetColors(Brushes.Transparent, Ui.ControlHover);
                pin.Click += delegate { ClipboardHistory.SetPinned(entry, !entry.Pinned); };
                StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
                buttons.Children.Add(pin);
                buttons.Children.Add(insert);
                Grid.SetColumn(buttons, 1);
                g.Children.Add(buttons);
            }
            return row;
        }

        void InsertIntoNote(ClipboardHistory.Entry e)
        {
            string text = e.Kind == ClipboardHistory.Kind.Files
                ? string.Join("\n", Array.ConvertAll(e.Text.Split('\n'), f => "- " + Path.GetFileName(f)))
                : e.Text;
            int at = editor.SelectionStart;
            editor.SelectedText = text;
            editor.SelectionLength = 0;
            editor.CaretIndex = at + text.Length;
            editor.Focus();
        }

        public override void OnShown()
        {
            RefreshRecent();
            // Put the cursor in the editor so you can type straight away.
            editor.Dispatcher.BeginInvoke(new Action(() => { editor.Focus(); editor.CaretIndex = editor.Text.Length; }), DispatcherPriority.Input);
        }

        public override void OnHidden() { KeepDraft(); }

        // ---------------------------------------------------------------- actions

        void NewNote()
        {
            if (Dirty && editor.Text.Trim().Length > 0 && !confirmDiscard)
            {
                // Don't throw away unsaved text on one click.
                confirmDiscard = true;
                confirmTimer.Stop();
                confirmTimer.Start();
                UpdateStatus("Unsaved changes: press + again to discard, or ✓ to save");
                return;
            }
            confirmDiscard = false;
            currentFile = null;
            savedText = "";
            editor.Text = "";
            NotesVault.ClearDraft();
            UpdateStatus(null);
            editor.Focus();
        }

        void SaveNote()
        {
            if (editor.Text.Trim().Length == 0) { UpdateStatus("Nothing to save yet: type a note first"); return; }
            try
            {
                NotesVault.Ensure();
                string path = NotesVault.Save(editor.Text, currentFile);
                currentFile = path;
                savedText = editor.Text;
                NotesVault.ClearDraft();
                UpdateStatus(null);
                RefreshRecent();
            }
            catch (Exception e)
            {
                UpdateStatus("Couldn't save: " + e.Message);
                statusDot.Background = Ui.Warning;
            }
        }

        void Open(string path)
        {
            if (Dirty && editor.Text.Trim().Length > 0 && path != currentFile)
            {
                UpdateStatus("Save (✓) or discard (+) this note before opening another");
                return;
            }
            string text = SafeRead(path);
            currentFile = path;
            savedText = text;
            editor.Text = text;
            NotesVault.ClearDraft();
            UpdateStatus(null);
            editor.Focus();
            editor.CaretIndex = editor.Text.Length;
        }

        void KeepDraft()
        {
            if (editor == null) return;
            if (Dirty) NotesVault.SaveDraft(editor.Text, currentFile);
            else NotesVault.ClearDraft();
        }

        // ---------------------------------------------------------------- display

        /// <summary>Title, the coloured dot and the status line. <paramref name="message"/> overrides the default text.</summary>
        void UpdateStatus(string message)
        {
            if (statusText == null) return;
            noteTitle.Text = currentFile != null ? Path.GetFileNameWithoutExtension(currentFile) : "New note";
            noteTitle.ToolTip = currentFile;
            bool dirty = Dirty && editor.Text.Length > 0;
            statusDot.Background = Unsaved;
            // No "Not saved" / "Saved" text: the highlighted ✓ shows there's something to save.
            // The line under the title only appears for warnings (e.g. "press + again to discard").
            statusText.Foreground = Unsaved;
            statusText.Text = message ?? "";
            ((FrameworkElement)statusText.Parent).Visibility = message != null ? Visibility.Visible : Visibility.Collapsed;
            // ✓ is an amber circle; it's full strength while there's something to save, softer otherwise.
            saveButton.Opacity = dirty ? 1 : 0.55;
        }

        void RefreshRecent()
        {
            if (recentRow == null) return;
            recentRow.Children.Clear();
            List<string> notes = NotesVault.Recent(2);
            if (notes.Count == 0)
            {
                recentRow.Children.Add(Ui.Label("Saved notes appear here", 12, Ui.TextFaint));
                return;
            }
            foreach (string n in notes)
            {
                string path = n;
                Pressable chip = new Pressable { Height = 26, CornerRadius = new CornerRadius(13), Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 0), MaxWidth = 140, ToolTip = "Open “" + Path.GetFileName(n) + "” here to edit" };
                chip.SetColors(Brushes.Transparent, Ui.Control);
                chip.BorderBrush = Ui.Divider;
                chip.BorderThickness = new Thickness(1);
                chip.Child = Ui.Label(Path.GetFileNameWithoutExtension(n), 12, path == currentFile ? Ui.Text : Ui.TextSecondary);
                chip.Click += delegate { Open(path); };
                recentRow.Children.Add(chip);
            }
        }

        static string SafeRead(string path)
        {
            try { return File.ReadAllText(path); } catch (Exception) { return ""; }
        }
    }
}
