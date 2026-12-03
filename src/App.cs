using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace SoundBox
{
    public sealed class Track : INotifyPropertyChanged
    {
        public string Source { get; private set; }
        public string Name { get { return Path.GetFileName(Source); } }
        public string Kind { get { return Path.GetExtension(Source).TrimStart('.').ToUpperInvariant(); } }
        public string Status { get; private set; }
        public string Detail { get; private set; }
        public string Ink { get; private set; }
        public event PropertyChangedEventHandler PropertyChanged;

        public Track(string source) { Source = source; Set("等待转换", source); }
        public void Set(string status, string detail, bool error = false)
        {
            Status = status; Detail = detail; Ink = error ? "#A63F30" : "#4B6551";
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(""));
        }
    }

    internal class App
    {
        readonly Window window;
        readonly ObservableCollection<Track> tracks = new ObservableCollection<Track>();
        readonly HashSet<string> known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly ComboBox formats;
        readonly TextBlock summary;
        readonly Button run;
        readonly ProgressBar progress;
        CancellationTokenSource cancel;
        bool closeAfterCancel;
        string folder;
        static readonly string[] Keys = { "original", "flac", "mp3", "wav", "alac", "aac", "opus" };
        static readonly string[] Names = { "原格式提取", "FLAC · 无损", "MP3", "WAV · 24 位 PCM", "ALAC · Apple 无损", "AAC · 256 kb/s", "Opus · 192 kb/s" };
        static readonly string[] Hints = {
            "保留原始音频编码和音质，自动识别文件后缀。",
            "适合无损收藏。源音频已是 FLAC 时直接提取。有损音源转存后仍保留原有音质。",
            "适合车载和便携播放器。源 MP3 直接提取，其他音频以 320 kb/s 编码。",
            "导出为 24 位整数 PCM，适合音频剪辑，文件较大。",
            "导出为 .m4a 文件，适合在 Apple 设备上保存无损音频。",
            "导出为 .m4a 文件，适合手机播放。",
            "使用可变码率编码，适合在较小的文件中保留较多声音细节。"
        };
        static readonly string Preference = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoundBoxNcm", "output.txt");
        T UI<T>(string name) where T : class { return (T)window.FindName(name); }

        App()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                window = (Window)XamlReader.Load(stream);
            formats = UI<ComboBox>("Formats");
            summary = UI<TextBlock>("Summary");
            run = UI<Button>("Run");
            progress = UI<ProgressBar>("Progress");
            formats.ItemsSource = Names;
            formats.SelectionChanged += delegate { UI<TextBlock>("Hint").Text = Hints[formats.SelectedIndex]; };
            formats.SelectedIndex = 0;
            folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "声匣导出");
            try
            {
                if (File.Exists(Preference))
                {
                    string saved = File.ReadAllText(Preference);
                    if (Directory.Exists(saved)) folder = saved;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            ShowFolder();
            UI<Button>("Browse").Click += delegate { ChooseFolder(); };
            UI<Button>("Open").Click += delegate {
                try { Directory.CreateDirectory(folder); Process.Start("explorer.exe", "\"" + folder + "\""); }
                catch (Exception ex) { Alert(ex.Message); }
            };
            UI<Button>("Add").Click += delegate {
                var picker = new OpenFileDialog { Filter = "网易云音乐文件 (*.ncm;*.uc)|*.ncm;*.uc", Multiselect = true };
                if (picker.ShowDialog(window) == true) AddFiles(picker.FileNames);
            };
            UI<Button>("Clear").Click += delegate {
                tracks.Clear(); known.Clear(); RefreshQueue(); summary.Text = "等待添加文件";
            };
            var queue = UI<ListBox>("Queue");
            queue.ItemsSource = tracks;
            queue.MouseDoubleClick += delegate {
                Track track = queue.SelectedItem as Track;
                if (track != null) MessageBox.Show(window, track.Detail, track.Name, MessageBoxButton.OK, MessageBoxImage.Information);
            };
            window.PreviewDragOver += delegate(object sender, DragEventArgs e) {
                e.Effects = cancel == null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            window.Drop += delegate(object sender, DragEventArgs e) {
                if (cancel == null && e.Data.GetDataPresent(DataFormats.FileDrop))
                    AddFiles((string[])e.Data.GetData(DataFormats.FileDrop));
            };
            run.Click += async delegate {
                if (cancel == null) await ConvertQueue();
                else { cancel.Cancel(); run.IsEnabled = false; run.Content = "正在取消"; }
            };
            window.Closing += delegate(object sender, CancelEventArgs e) {
                if (cancel != null) { e.Cancel = true; closeAfterCancel = true; cancel.Cancel(); }
            };
            RefreshQueue();
        }

        void Alert(string text) { MessageBox.Show(window, text, "声匣", MessageBoxButton.OK, MessageBoxImage.Warning); }
        void ShowFolder()
        {
            var label = UI<TextBlock>("Destination");
            label.Text = folder; label.ToolTip = folder;
        }
        void ChooseFolder()
        {
            using (var picker = new Forms.FolderBrowserDialog { Description = "选择转换后的音乐保存位置", SelectedPath = Directory.Exists(folder) ? folder : "" })
            {
                var owner = new Forms.NativeWindow();
                owner.AssignHandle(new System.Windows.Interop.WindowInteropHelper(window).Handle);
                try { if (picker.ShowDialog(owner) != Forms.DialogResult.OK) return; }
                finally { owner.ReleaseHandle(); }
                folder = picker.SelectedPath;
                ShowFolder();
                try { Directory.CreateDirectory(Path.GetDirectoryName(Preference)); File.WriteAllText(Preference, folder); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        void AddFiles(IEnumerable<string> paths)
        {
            int skipped = 0;
            foreach (string path in paths)
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if ((ext != ".ncm" && ext != ".uc") || !File.Exists(path)) { skipped++; continue; }
                string full = Path.GetFullPath(path);
                if (known.Add(full)) tracks.Add(new Track(full));
            }
            RefreshQueue();
            summary.Text = tracks.Count == 0 ? "等待添加文件" : "准备转换 " + tracks.Count + " 个文件";
            if (skipped > 0) summary.Text += "　·　已跳过 " + skipped + " 个不支持的项目";
        }
        void RefreshQueue()
        {
            bool empty = tracks.Count == 0;
            UI<FrameworkElement>("DropArea").Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            UI<Button>("Clear").Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            UI<TextBlock>("QueueTitle").Text = empty ? "文件队列" : "文件队列 · " + tracks.Count;
            progress.Visibility = Visibility.Collapsed;
            run.IsEnabled = !empty;
            run.Content = "开始转换";
        }

        async Task ConvertQueue()
        {
            if (tracks.Count == 0) return;
            cancel = new CancellationTokenSource();
            var token = cancel.Token;
            string format = Keys[formats.SelectedIndex];
            int success = 0, failed = 0;
            var controls = new Control[] { formats, UI<Button>("Browse"), UI<Button>("Clear"), UI<Button>("Add") };
            foreach (var c in controls) c.IsEnabled = false;
            run.Content = "取消转换";
            progress.Maximum = tracks.Count; progress.Value = 0; progress.Visibility = Visibility.Visible;
            foreach (Track track in tracks) track.Set("等待转换", track.Source);
            try
            {
                foreach (Track track in tracks)
                {
                    if (token.IsCancellationRequested) break;
                    summary.Text = "正在转换 " + (success + failed + 1) + " / " + tracks.Count + "　" + track.Name;
                    track.Set("转换中…", track.Source);
                    try
                    {
                        string result = await Task.Run(() => Audio.Export(track.Source, folder, format, token));
                        track.Set("已导出 · " + Path.GetFileName(result), result);
                        success++;
                    }
                    catch (OperationCanceledException) { track.Set("已取消", track.Source); break; }
                    catch (Exception ex) { track.Set("失败 · " + ex.Message.Split('\n')[0], ex.Message, true); failed++; }
                    progress.Value = success + failed;
                }
                int remaining = tracks.Count - success - failed;
                summary.Text = "已导出 " + success + " 个" + (failed > 0 ? "　·　失败 " + failed + " 个（双击查看）" : "") +
                    (remaining > 0 ? "　·　未完成 " + remaining + " 个" : "");
            }
            finally
            {
                cancel.Dispose(); cancel = null;
                foreach (var c in controls) c.IsEnabled = true;
                run.IsEnabled = true; run.Content = "再次转换全部";
                if (closeAfterCancel) window.Close();
            }
        }

        [STAThread]
        static void Main(string[] args)
        {
            var app = new Application();
            var ui = new App();
            if (args.Length > 0) ui.AddFiles(args);
            app.Run(ui.window);
        }
    }
}
