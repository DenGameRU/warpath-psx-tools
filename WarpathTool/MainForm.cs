using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using WarpathTool.Core;

namespace WarpathTool
{
    public class MainForm : Form
    {
        /// <summary>Marker tag for non-selectable group nodes in the tree.</summary>
        sealed class GroupTag { }

        string _gameRoot;
        List<RscArchive> _archives = new List<RscArchive>();

        TreeView _tree;
        TextBox _search;
        PictureBox _preview;
        Label _previewLabel;
        Panel _viewport;
        TrackBar _frameBar;
        Label _status, _title, _info;
        CheckBox _chkPlay, _chkWire, _chkTex, _chkCull;
        Timer _animTimer;
        Button _btnOpen, _btnExport, _btnExportAll, _btnObj, _btnReset;
        ListBox _clipList;
        Label _clipLabel;

        // current GAF model
        GafModel _model;
        // current BSD level
        BsdLevel _level;
        VramAtlas _atlas;
        TimImage _texture;
        Bitmap _previewBitmap;
        MeshRenderer _renderer = new MeshRenderer();
        int _frame;
        string _curName = "";
        RscEntry _curEntry;
        RscArchive _curArchive;
        bool _autoUpgraded;
        string _curBsdPath;
        List<AnimClip> _clips = new List<AnimClip>();
        AnimClip _clip;

        public MainForm() : this(null, null, false) { }

        public MainForm(string openFolder, string selectName, bool autoplay)
        {
            Text = "Warpath: Jurassic Park — Resource Viewer";
            Width = 1340; Height = 860;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(1000, 660);
            KeyPreview = true;
            BackColor = Color.FromArgb(26, 28, 34);
            ForeColor = Color.FromArgb(226, 230, 238);
            Font = new Font("Segoe UI", 9f);
            DoubleBuffered = true;

            BuildUi();

            if (!string.IsNullOrEmpty(openFolder) && Directory.Exists(openFolder)) LoadGame(openFolder);
            else TryAutoFindGame();

            if (!string.IsNullOrEmpty(selectName))
            {
                Shown += (s, e) =>
                {
                    var node = FindNodeByName(selectName);
                    if (node != null) { _tree.SelectedNode = node; node.EnsureVisible(); }
                    if (autoplay && _model != null && _model.FrameCount > 1) _chkPlay.Checked = true;
                };
            }
        }

        TreeNode FindNodeByName(string name)
        {
            // the tree is nested: group -> archive -> resource, or group -> file
            foreach (TreeNode root in _tree.Nodes)
            {
                var hit = FindRecursive(root, name);
                if (hit != null) return hit;
            }
            return null;
        }

        TreeNode FindRecursive(TreeNode node, string name)
        {
            if (string.Equals(node.Text, name, StringComparison.OrdinalIgnoreCase)) return node;
            // resources are stored by bare file name in the tree
            if (node.Tag is RscEntry re && string.Equals(re.FileName, name, StringComparison.OrdinalIgnoreCase))
                return node;
            if (node.Tag is string p && string.Equals(Path.GetFileName(p), name, StringComparison.OrdinalIgnoreCase))
                return node;
            foreach (TreeNode c in node.Nodes)
            {
                var hit = FindRecursive(c, name);
                if (hit != null) return hit;
            }
            return null;
        }

        void BuildUi()
        {
            // ---- top toolbar
            var top = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Color.FromArgb(36, 39, 47), Padding = new Padding(8, 8, 8, 8) };
            _btnOpen = MakeButton(top, "Открыть папку игры…", 8, 172, (s, e) => ChooseGame());
            _btnExport = MakeButton(top, "Экспорт выбранного", 188, 158, (s, e) => ExportSelected());
            _btnObj = MakeButton(top, "Экспорт в OBJ…", 354, 132, (s, e) => ExportObj());
            _btnExportAll = MakeButton(top, "Все текстуры → PNG", 494, 160, (s, e) => ExportAllTextures());
            _title = new Label
            {
                AutoSize = false, Dock = DockStyle.Right, Width = 420, TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Color.FromArgb(150, 158, 172), Text = ""
            };
            top.Controls.Add(_title);

            // ---- status bar
            _status = new Label
            {
                Dock = DockStyle.Bottom, Height = 24, BackColor = Color.FromArgb(20, 22, 27),
                ForeColor = Color.FromArgb(150, 158, 172), TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 0, 0), Text = "  Готово."
            };

            // ---- left: search + tree
            var leftPanel = new Panel { Dock = DockStyle.Left, Width = 330, BackColor = Color.FromArgb(22, 24, 30) };
            _search = new TextBox
            {
                Dock = DockStyle.Top, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.FromArgb(32, 35, 43),
                ForeColor = Color.FromArgb(220, 226, 236), Height = 26
            };
            var searchHost = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(8, 6, 8, 4), BackColor = Color.FromArgb(22, 24, 30) };
            searchHost.Controls.Add(_search);
            _search.TextChanged += (s, e) => FilterTree(_search.Text);

            _tree = new TreeView
            {
                Dock = DockStyle.Fill, BackColor = Color.FromArgb(22, 24, 30),
                ForeColor = Color.FromArgb(216, 222, 232), BorderStyle = BorderStyle.None,
                HideSelection = false, ShowLines = false, FullRowSelect = true,
                ItemHeight = 21, PathSeparator = "\\", Indent = 14
            };
            _tree.AfterSelect += Tree_AfterSelect;
            _tree.NodeMouseDoubleClick += (s, e) => ExportSelected();
            leftPanel.Controls.Add(_tree);
            leftPanel.Controls.Add(searchHost);

            // ---- right: preview + animation clips
            var rightPanel = new Panel { Dock = DockStyle.Right, Width = 330, BackColor = Color.FromArgb(22, 24, 30), Padding = new Padding(6) };

            _previewLabel = new Label
            {
                Dock = DockStyle.Top, Height = 26, TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.FromArgb(150, 158, 172), Text = "Текстура"
            };
            _preview = new PictureBox { Dock = DockStyle.Top, Height = 250, BackColor = Color.FromArgb(16, 18, 22), SizeMode = PictureBoxSizeMode.Zoom };

            _clipLabel = new Label
            {
                Dock = DockStyle.Top, Height = 24, TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(150, 158, 172), Text = "  Анимации", Padding = new Padding(2, 0, 0, 0)
            };
            _clipList = new ListBox
            {
                Dock = DockStyle.Fill, BackColor = Color.FromArgb(26, 29, 36),
                ForeColor = Color.FromArgb(216, 222, 232), BorderStyle = BorderStyle.None,
                IntegralHeight = false, ItemHeight = 20
            };
            _clipList.SelectedIndexChanged += Clip_Selected;

            rightPanel.Controls.Add(_clipList);
            rightPanel.Controls.Add(_clipLabel);
            rightPanel.Controls.Add(_preview);
            rightPanel.Controls.Add(_previewLabel);

            // ---- centre: viewport + controls
            var centre = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(26, 28, 34) };

            var controls = new Panel { Dock = DockStyle.Bottom, Height = 86, BackColor = Color.FromArgb(36, 39, 47), Padding = new Padding(10, 8, 10, 8) };
            _chkPlay = new CheckBox { Left = 12, Top = 8, AutoSize = true, Text = "Проигрывать анимацию" };
            _chkWire = new CheckBox { Left = 190, Top = 8, AutoSize = true, Text = "Каркас" };
            _chkTex = new CheckBox { Left = 275, Top = 8, AutoSize = true, Text = "Текстура", Checked = true };
            _chkCull = new CheckBox { Left = 366, Top = 8, AutoSize = true, Text = "Отсечение граней", Checked = true };
            _btnReset = MakeButton(controls, "Сбросить вид", 500, 118, (s, e) => ResetView());
            _btnReset.Top = 4; _btnReset.Height = 26;

            _chkPlay.CheckedChanged += (s, e) => ToggleAnim();
            _chkWire.CheckedChanged += (s, e) => { _renderer.Wireframe = _chkWire.Checked; _viewport.Invalidate(); };
            _chkTex.CheckedChanged += (s, e) => { _renderer.Textured = _chkTex.Checked; _viewport.Invalidate(); };
            _chkCull.CheckedChanged += (s, e) => { _renderer.BackfaceCull = _chkCull.Checked; _viewport.Invalidate(); };

            var frameHost = new Panel { Left = 10, Top = 42, Width = 620, Height = 34 };
            _frameBar = new TrackBar
            {
                Dock = DockStyle.Fill, Minimum = 0, Maximum = 0, TickStyle = TickStyle.None,
                Enabled = false, SmallChange = 1, LargeChange = 5
            };
            _frameBar.Scroll += (s, e) => { _frame = _frameBar.Value; UpdateInfo(); _viewport.Invalidate(); };
            frameHost.Controls.Add(_frameBar);

            _info = new Label { Left = 646, Top = 46, AutoSize = true, ForeColor = Color.FromArgb(150, 158, 172), Text = "" };

            controls.Controls.AddRange(new Control[] { _chkPlay, _chkWire, _chkTex, _chkCull, _btnReset, frameHost, _info });

            _viewport = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(16, 18, 22) };
            _viewport.Paint += Viewport_Paint;
            _viewport.MouseDown += Viewport_MouseDown;
            _viewport.MouseMove += Viewport_MouseMove;
            _viewport.MouseUp += (s, e) => _dragging = false;
            _viewport.MouseWheel += Viewport_MouseWheel;
            _viewport.DoubleClick += (s, e) => ResetView();
            typeof(Panel).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.SetValue(_viewport, true, null);

            centre.Controls.Add(_viewport);
            centre.Controls.Add(controls);

            // docking order: add in reverse priority so Fill gets the remainder
            Controls.Add(centre);
            Controls.Add(rightPanel);
            Controls.Add(leftPanel);
            Controls.Add(_status);
            Controls.Add(top);

            _animTimer = new Timer { Interval = 55 };
            _animTimer.Tick += (s, e) => AdvanceFrame();

            KeyDown += MainForm_KeyDown;
        }

        Button MakeButton(Control parent, string text, int left, int width, EventHandler click)
        {
            var b = new Button
            {
                Text = text, Left = left, Top = 2, Height = 28, Width = width,
                FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(54, 59, 71),
                ForeColor = Color.FromArgb(232, 236, 243), TabStop = false
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(78, 84, 98);
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(70, 77, 92);
            b.Click += click;
            parent.Controls.Add(b);
            return b;
        }

        void TryAutoFindGame()
        {
            string[] cands =
            {
                @"D:\Warpath Jurassic Park",
                @"C:\Warpath Jurassic Park",
                Path.GetFullPath(Path.Combine(Application.StartupPath, "..", "..", "..", "..", "..")),
            };
            foreach (var c in cands)
            {
                if (Directory.Exists(Path.Combine(c, "DATA"))) { LoadGame(c); return; }
            }
            _status.Text = "  Папка игры не найдена — нажмите «Открыть папку игры…».";
        }

        void ChooseGame()
        {
            using (var dlg = new FolderBrowserDialog { Description = "Выберите папку Warpath: Jurassic Park (в ней есть DATA)" })
                if (dlg.ShowDialog() == DialogResult.OK) LoadGame(dlg.SelectedPath);
        }

        void LoadGame(string folder)
        {
            _gameRoot = folder;
            _archives = RscArchive.ScanGame(folder);
            var bsds = RscArchive.ScanBsdFiles(folder);
            var tafs = RscArchive.ScanTafFiles(folder);

            _tree.BeginUpdate();
            _tree.Nodes.Clear();
            int total = 0;

            // --- RSC archives
            var rscRoot = new TreeNode($"Архивы RSC ({_archives.Count})") { Tag = new GroupTag() };
            foreach (var a in _archives)
            {
                var an = new TreeNode(Path.GetFileName(a.FilePath)) { Tag = a };
                int tim = 0, gaf = 0, other = 0;
                foreach (var e in a.Entries)
                {
                    if (e.Extension == "tim") tim++;
                    else if (e.Extension == "gaf") gaf++;
                    else other++;
                    an.Nodes.Add(new TreeNode(e.FileName) { Tag = e });
                }
                an.Text = $"{Path.GetFileName(a.FilePath)}   [tim {tim}, gaf {gaf}" + (other > 0 ? $", проч. {other}" : "") + "]";
                rscRoot.Nodes.Add(an);
                total += a.Entries.Count;
            }
            _tree.Nodes.Add(rscRoot);

            // --- levels (BSD under DATA\BSD)
            var levels = bsds.Where(p => p.IndexOf(@"\BSD\", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (levels.Count > 0)
            {
                var ln = new TreeNode($"Уровни / арены ({levels.Count})") { Tag = new GroupTag() };
                foreach (var p in levels)
                {
                    string act = Path.GetFileName(Path.GetDirectoryName(p));
                    var n = new TreeNode($"{act}\\{Path.GetFileName(p)}") { Tag = p };
                    ln.Nodes.Add(n);
                    total++;
                }
                _tree.Nodes.Add(ln);
            }

            // --- dino body meshes
            var dinoBsd = bsds.Where(p => p.IndexOf(@"\DINOS\", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (dinoBsd.Count > 0)
            {
                var dn = new TreeNode($"Модели динозавров BSD ({dinoBsd.Count})") { Tag = new GroupTag() };
                foreach (var p in dinoBsd)
                {
                    string dino = Path.GetFileName(Path.GetDirectoryName(p));
                    dn.Nodes.Add(new TreeNode($"{dino}\\{Path.GetFileName(p)}") { Tag = p });
                    total++;
                }
                _tree.Nodes.Add(dn);
            }

            // --- TAF atlases
            if (tafs.Count > 0)
            {
                var tn = new TreeNode($"Текстурные атласы TAF ({tafs.Count})") { Tag = new GroupTag() };
                foreach (var p in tafs)
                    tn.Nodes.Add(new TreeNode(Path.GetFileName(p)) { Tag = p });
                _tree.Nodes.Add(tn);
                total += tafs.Count;
            }

            _tree.EndUpdate();
            _status.Text = $"  Загружено {_archives.Count} архивов RSC, {bsds.Count} BSD, {tafs.Count} TAF — {folder}";
            _title.Text = $"{_archives.Count} RSC / {bsds.Count} BSD / {tafs.Count} TAF";
        }

        void FilterTree(string q)
        {
            q = (q ?? "").Trim();
            _tree.BeginUpdate();
            foreach (TreeNode root in _tree.Nodes)
            {
                bool anyRoot = false;
                foreach (TreeNode an in root.Nodes)
                {
                    bool any = false;
                    if (an.Nodes.Count == 0)
                    {
                        bool vis = q.Length == 0 || an.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                        an.ForeColor = vis ? Color.FromArgb(216, 222, 232) : Color.FromArgb(90, 96, 108);
                        if (vis) any = true;
                    }
                    else
                    {
                        foreach (TreeNode en in an.Nodes)
                        {
                            bool vis = q.Length == 0 || en.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                                                         || an.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                            en.ForeColor = vis ? Color.FromArgb(216, 222, 232) : Color.FromArgb(90, 96, 108);
                            if (vis) any = true;
                        }
                    }
                    if (any) anyRoot = true;
                    if (q.Length == 0) an.Collapse();
                }
                root.NodeFont = new Font(Font, anyRoot ? FontStyle.Bold : FontStyle.Regular);
            }
            _tree.EndUpdate();
        }

        void Tree_AfterSelect(object sender, TreeViewEventArgs e)
        {
            if (e.Node?.Tag == null) return;
            if (e.Node.Tag is GroupTag) return;   // group node
            if (e.Node.Tag is RscArchive) return;

            if (e.Node.Tag is RscEntry re)
            {
                var arc = FindArchive(e.Node);
                if (arc == null) return;
                try
                {
                    _curEntry = re; _curArchive = arc; _curBsdPath = null; _curName = re.FileName;
                    ShowResource(re, arc.ReadEntry(re), arc);
                }
                catch (Exception ex)
                {
                    _status.Text = "  Ошибка чтения " + re.FileName + ": " + ex.Message;
                }
                return;
            }

            if (e.Node.Tag is string path && File.Exists(path))
            {
                _curEntry = null; _curArchive = null; _curBsdPath = path;
                _curName = Path.GetFileName(path);
                string ext = Path.GetExtension(path).ToLowerInvariant();
                try
                {
                    if (ext == ".bsd") ShowBsd(path);
                    else if (ext == ".taf") ShowTaf(path);
                }
                catch (Exception ex)
                {
                    _status.Text = "  Ошибка чтения " + _curName + ": " + ex.Message;
                }
            }
        }

        RscArchive FindArchive(TreeNode node)
        {
            while (node != null && !(node.Tag is RscArchive)) node = node.Parent;
            return node?.Tag as RscArchive;
        }

        void ClearScene()
        {
            _animTimer.Stop(); _chkPlay.Checked = false;
            _model = null; _level = null; _texture = null;
            _clips.Clear(); _clip = null;
            _clipList.Items.Clear();
            _frameBar.Enabled = false; _frameBar.Maximum = 0;
        }

        void ShowBsd(string path)
        {
            ClearScene();
            SetPreview(null, "—");

            byte[] d = File.ReadAllBytes(path);
            string dir = Path.GetDirectoryName(path);
            string baseName = Path.GetFileNameWithoutExtension(path);

            // Dino body meshes live under DATA\DINOS\<DINO>\<DINO>nn.BSD and are
            // GTE display lists, not flat arena meshes — they need the archive's
            // GAF. Arena meshes live under DATA\BSD\ACT_n\ and parse as BsdLevel.
            bool isDino = path.IndexOf(@"\DINOS\", StringComparison.OrdinalIgnoreCase) >= 0;
            if (isDino)
            {
                ShowDinoMesh(path, baseName);
                return;
            }

            _level = BsdLevel.Load(d);

            // A level does not reference a TIM file: each face carries a PSX texture
            // PAGE id (28..31) plus 0..255 texel offsets inside that page. The .TAF
            // next to the .BSD is a dump of the whole texture area, so compose every
            // TIM in it at its own VRAM address and sample the result by page+UV.
            _atlas = LoadVramAtlas(path, _level);
            if (_atlas != null)
            {
                try { SetPreview(_atlas.ToBitmap(0, 0, 0, 0), $"VRAM {VramAtlas.Width}×{VramAtlas.Height} (TIM {_atlas.TimCount})"); }
                catch { }
            }
            else SetPreview(null, "TAF не найден");

            ResetView();
            UpdateInfo();
            var pages = _level.Triangles.GroupBy(t => (int)t.Unk1).Select(g => g.Key).OrderBy(x => x).ToList();
            _status.Text = $"  {Path.GetFileName(path)} — уровень: {_level.VertexCount} вершин, " +
                           $"{_level.TriangleCount} треугольников" +
                           (_atlas != null ? $", страниц текстур: {pages.Count} [{string.Join(",", pages)}]" : ", без текстуры");
            _viewport.Invalidate();
        }

        /// <summary>
        /// Compose the arena's VRAM texture area from the .TAF beside the .BSD.
        /// Returns null when there is no TAF.
        /// </summary>
        VramAtlas LoadVramAtlas(string bsdPath, BsdLevel lvl)
        {
            try
            {
                string taf = Path.ChangeExtension(bsdPath, ".TAF");
                if (!File.Exists(taf)) taf = Path.ChangeExtension(bsdPath, ".taf");
                if (!File.Exists(taf)) return null;
                var tims = TimReader.ReadAllFromTaf(File.ReadAllBytes(taf));
                if (tims.Count == 0) return null;
                return VramAtlas.Build(tims);
            }
            catch { return null; }
        }

        /// <summary>
        /// A dino BSD is a GTE display list. Rather than reimplement the PSX packet
        /// format, load the matching GAF from the same folder's .RSC archive, which
        /// holds both the mesh and the full frame array.
        /// </summary>
        void ShowDinoMesh(string bsdPath, string baseName)
        {
            string dir = Path.GetDirectoryName(bsdPath);

            // TREX11.BSD -> look in TREX.RSC / TREX1A.RSC ... for a .gaf
            var arcs = _archives.Where(a =>
                string.Equals(Path.GetDirectoryName(a.FilePath), dir, StringComparison.OrdinalIgnoreCase)).ToList();

            RscEntry gaf = null; RscArchive gafArc = null;
            foreach (var a in arcs)
                foreach (var e in a.Entries)
                    if (e.Extension == "gaf")
                    {
                        // prefer the biggest gaf: the full action set, not a 25-frame stub
                        if (gaf == null || e.Size > gaf.Size) { gaf = e; gafArc = a; }
                    }

            if (gaf == null)
            {
                _status.Text = $"  {baseName}.BSD — это GTE display list; GAF в архиве рядом не найден.";
                _viewport.Invalidate();
                return;
            }

            try
            {
                var bytes = gafArc.ReadEntry(gaf);
                _model = GafModel.Load(bytes);
                _curEntry = gaf; _curArchive = gafArc; _curName = gaf.FileName;
                _texture = TextureResolver.Load(gaf, gafArc);
                if (_texture != null) SetPreview(_texture.ToBitmap(), $"текстура {_texture.Width}×{_texture.Height}");
                else SetPreview(null, "текстура не найдена");

                BuildClips();

                _frameBar.Maximum = Math.Max(0, _model.FrameCount - 1);
                _frameBar.Enabled = _model.FrameCount > 1;
                ResetView();
                UpdateInfo();
                _status.Text = $"  {baseName}.BSD → {gaf.FileName} — {_model.VertexCount} вершин, " +
                               $"{_model.Triangles.Count} треугольников, {_model.FrameCount} кадров, " +
                               $"{_clips.Count} анимац.";
            }
            catch (Exception ex)
            {
                _status.Text = "  Ошибка чтения " + gaf.FileName + ": " + ex.Message;
            }
            _viewport.Invalidate();
        }

        void ShowTaf(string path)
        {
            ClearScene();
            var all = TimReader.ReadAllFromTaf(File.ReadAllBytes(path));
            if (all.Count == 0)
            {
                SetPreview(null, "TIM не найден");
                _status.Text = $"  {Path.GetFileName(path)} — TIM не найден";
                return;
            }
            var big = all.OrderByDescending(t => t.Width * t.Height).First();
            SetPreview(big.ToBitmap(), $"атлас {big.Width}×{big.Height} (всего {all.Count} TIM)");
            _status.Text = $"  {Path.GetFileName(path)} — атлас: {all.Count} текстур, " +
                           $"крупнейшая {big.Width}×{big.Height}";
        }

        void ShowResource(RscEntry re, byte[] d, RscArchive arc)
        {
            ClearScene();
            SetPreview(null, "Текстура");

            string ext = re.Extension;
            if (ext == "tim" && TimReader.IsTim(d))
            {
                var tim = TimReader.Read(d);
                SetPreview(tim.ToBitmap(), $"{tim.Width}×{tim.Height}");
                _status.Text = $"  {re.FileName} — TIM {tim.Width}×{tim.Height}, " +
                    (tim.Bpp == 0 ? "4" : tim.Bpp == 1 ? "8" : tim.Bpp == 2 ? "16" : "24") + " bpp" +
                    (tim.Clut != null ? $", палитра {tim.Clut.Length}" : "");
            }
            else if (ext == "gaf")
            {
                _model = GafModel.Load(d);

                // A dino ships as six per-variant archives (trex1a..trex2c) plus,
                // for the two playable animals, one long archive holding every
                // action (trex.gaf / raptor.gaf = 115 frames). The short ones all
                // contain the *same* single loop, so opening them shows "1 анимация".
                // If a longer sibling exists in the same folder, prefer it: that is
                // the file the user actually wants when they click a dinosaur.
                RscEntry better = FindFullAnimSet(re, arc, out RscArchive betterArc);
                if (better != null)
                {
                    d = betterArc.ReadEntry(better);
                    _model = GafModel.Load(d);
                    _curEntry = better; _curArchive = betterArc; _curName = better.FileName;
                    re = better; arc = betterArc;
                    _autoUpgraded = true;
                }
                else _autoUpgraded = false;

                _texture = FindTextureFor(re, arc);
                if (_texture != null) SetPreview(_texture.ToBitmap(), $"текстура {_texture.Width}×{_texture.Height}");
                else SetPreview(null, "текстура не найдена");

                BuildClips();

                _frameBar.Maximum = Math.Max(0, _model.FrameCount - 1);
                _frameBar.Enabled = _model.FrameCount > 1;
                ResetView();
                UpdateInfo();
                _status.Text = $"  {re.FileName} — {_model.VertexCount} вершин, {_model.Triangles.Count} треугольников, " +
                               $"{_model.FrameCount} кадров, {_clips.Count} анимац." +
                               (_autoUpgraded ? "  (открыт полный набор действий)" : "");
            }
            else
            {
                SetPreview(null, "—");
                _status.Text = $"  {re.FileName} — {d.Length} байт (предпросмотр для .{ext} не поддерживается)";
            }
            _viewport.Invalidate();
        }

        /// <summary>
        /// Dino animations ship as six per-variant archives that all contain the
        /// same single loop, plus — for the two playable animals — one long archive
        /// with every action (trex.gaf / raptor.gaf, 115 frames). Clicking a stub
        /// therefore shows "1 анимация", which is what made the animation list look
        /// broken. If a longer sibling GAF exists in the same folder, return it so
        /// the caller can open the full action set instead.
        /// </summary>
        RscEntry FindFullAnimSet(RscEntry current, RscArchive arc, out RscArchive found)
        {
            found = null;
            if (current == null || arc == null) return null;

            string dir = Path.GetDirectoryName(arc.FilePath) ?? "";
            int curFrames = _model != null ? _model.FrameCount : 0;

            RscEntry best = null;
            foreach (var a in _archives)
            {
                if (!string.Equals(Path.GetDirectoryName(a.FilePath), dir, StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (var e in a.Entries)
                {
                    if (e.Extension != "gaf") continue;
                    if (ReferenceEquals(e, current)) continue;
                    // a clearly longer animation is the full action set
                    if (e.Size <= current.Size * 1.5) continue;
                    if (best == null || e.Size > best.Size) { best = e; found = a; }
                }
            }
            if (best == null) return null;

            // confirm it really holds more frames before switching
            try
            {
                var probe = GafModel.Load(found.ReadEntry(best));
                if (probe.FrameCount <= curFrames) return null;
            }
            catch { return null; }

            return best;
        }

        void BuildClips()
        {
            _clips = ClipDetector.Detect(_model);
            _clipList.BeginUpdate();
            _clipList.Items.Clear();
            foreach (var c in _clips) _clipList.Items.Add(c.ToString());
            _clipList.EndUpdate();

            if (_clips.Count > 0)
            {
                _clipList.SelectedIndex = 0;
                SelectClip(_clips[0]);
            }

            // Twelve of the fourteen dinosaurs ship with a single 20-31 frame loop
            // in every one of their six per-variant archives — the game data simply
            // holds one action for them. Only T-Rex and Raptor have a long file with
            // several actions. Say so, otherwise "1 анимация" looks like a bug.
            _clipLabel.Text = _clips.Count > 1
                ? $"  Анимации ({_clips.Count})"
                : $"  Анимации (1 — в данных одна)";
        }

        void SelectClip(AnimClip c)
        {
            _clip = c;
            _frame = c.Start;
            _frameBar.Minimum = c.Start;
            _frameBar.Maximum = c.End;
            _frameBar.Value = Math.Max(_frameBar.Minimum, Math.Min(_frameBar.Maximum, _frame));
            UpdateInfo();
            _viewport.Invalidate();
        }

        void Clip_Selected(object sender, EventArgs e)
        {
            int i = _clipList.SelectedIndex;
            if (i < 0 || i >= _clips.Count) return;
            SelectClip(_clips[i]);
        }

        void SetPreview(Bitmap bmp, string caption)
        {
            _preview.Image = null;
            _previewBitmap?.Dispose();
            _previewBitmap = bmp;
            _preview.Image = bmp;
            _previewLabel.Text = caption;
        }

        TimImage FindTextureFor(RscEntry re, RscArchive arc) => TextureResolver.Load(re, arc);

        void ResetView()
        {
            if (_level != null)
            {
                // arenas are large and flat: look down on them
                _renderer.Yaw = 0.55f; _renderer.Pitch = 0.95f;
            }
            else
            {
                _renderer.Yaw = 0.65f; _renderer.Pitch = 0.12f;
            }
            _renderer.Zoom = 1f;
            _renderer.PanX = 0; _renderer.PanY = 0;
            _viewport.Invalidate();
        }

        void UpdateInfo()
        {
            if (_model != null)
            {
                string clipInfo = _clip != null ? $"[{_clip.Name}] " : "";
                _info.Text = $"{clipInfo}кадр {_frame + 1} / {Math.Max(1, _model.FrameCount)}";
            }
            else if (_level != null)
                _info.Text = "уровень";
            else _info.Text = "";
        }

        void ToggleAnim()
        {
            bool can = _model != null && _model.FrameCount > 1;
            if (_chkPlay.Checked && can) _animTimer.Start();
            else _animTimer.Stop();
        }

        void AdvanceFrame()
        {
            if (_model == null || _model.FrameCount <= 1) return;
            int lo = _clip?.Start ?? 0;
            int hi = _clip?.End ?? (_model.FrameCount - 1);
            _frame++;
            if (_frame > hi) _frame = lo;
            if (_frameBar.Value != _frame) _frameBar.Value = Math.Max(_frameBar.Minimum, Math.Min(_frameBar.Maximum, _frame));
            UpdateInfo();
            _viewport.Invalidate();
        }

        void Viewport_Paint(object sender, PaintEventArgs e)
        {
            if (_model == null && _level == null)
            {
                using (var f = new SolidBrush(Color.FromArgb(70, 76, 90)))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    e.Graphics.DrawString("Выберите модель (.GAF) или уровень (.BSD) в списке слева", Font, f,
                        new RectangleF(0, 0, _viewport.Width, _viewport.Height), sf);
                return;
            }
            int w = _viewport.ClientSize.Width, h = _viewport.ClientSize.Height;
            if (w < 2 || h < 2) return;
            if (_renderer.Width != w || _renderer.Height != h) _renderer.Resize(w, h);

            if (_model != null)
            {
                var pose = _model.GetPose(_frame);
                _model.ComputeNormals(pose);
                _renderer.Render(_model, pose, _texture);
            }
            else
            {
                _renderer.RenderLevelAtlas(_level, _chkTex.Checked ? _atlas : null);
            }

            using (var bmp = _renderer.ToBitmap())
                e.Graphics.DrawImageUnscaled(bmp, 0, 0);
        }

        bool _dragging; Point _last;

        void Viewport_MouseDown(object sender, MouseEventArgs e) { _dragging = true; _last = e.Location; }

        void Viewport_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            int dx = e.X - _last.X, dy = e.Y - _last.Y; _last = e.Location;
            if (e.Button == MouseButtons.Left)
            {
                // Yaw is negated: model space puts the snout at -Z, so Yaw += dx
                // would swing the model left when the user drags right.
                _renderer.Yaw -= dx * 0.01f;
                _renderer.Pitch = Math.Max(-1.5f, Math.Min(1.5f, _renderer.Pitch + dy * 0.01f));
            }
            else if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Middle)
            {
                _renderer.PanX += dx; _renderer.PanY += dy;
            }
            _viewport.Invalidate();
        }

        void Viewport_MouseWheel(object sender, MouseEventArgs e)
        {
            _renderer.Zoom = Math.Max(0.15f, Math.Min(10f, _renderer.Zoom * (e.Delta > 0 ? 1.12f : 1 / 1.12f)));
            _viewport.Invalidate();
        }

        void MainForm_KeyDown(object sender, KeyEventArgs e)
        {
            if (_model == null) return;
            int lo = _clip?.Start ?? 0;
            int hi = _clip?.End ?? (_model.FrameCount - 1);
            if (e.KeyCode == Keys.Space) _chkPlay.Checked = !_chkPlay.Checked;
            if (e.KeyCode == Keys.Left && _frame > lo) { _frame--; Sync(); }
            if (e.KeyCode == Keys.Right && _frame < hi) { _frame++; Sync(); }
        }

        void Sync() { _frameBar.Value = Math.Max(_frameBar.Minimum, Math.Min(_frameBar.Maximum, _frame)); UpdateInfo(); _viewport.Invalidate(); }

        // ---------------- export ----------------

        void ExportSelected()
        {
            if (_curEntry != null && _curArchive != null)
            {
                using (var dlg = new SaveFileDialog { FileName = _curEntry.FileName })
                {
                    if (dlg.ShowDialog() != DialogResult.OK) return;
                    File.WriteAllBytes(dlg.FileName, _curArchive.ReadEntry(_curEntry));
                    _status.Text = "  Сохранено: " + dlg.FileName;
                }
                return;
            }
            if (!string.IsNullOrEmpty(_curBsdPath) && File.Exists(_curBsdPath))
            {
                using (var dlg = new SaveFileDialog { FileName = Path.GetFileName(_curBsdPath) })
                {
                    if (dlg.ShowDialog() != DialogResult.OK) return;
                    File.Copy(_curBsdPath, dlg.FileName, true);
                    _status.Text = "  Сохранено: " + dlg.FileName;
                }
            }
        }

        void ExportObj()
        {
            if (_model == null && _level == null)
            {
                MessageBox.Show("Сначала выберите модель (.GAF) или уровень (.BSD).", "Экспорт OBJ",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string def = (_model != null && _curEntry != null)
                ? Path.GetFileNameWithoutExtension(_curEntry.FileName) + ".obj"
                : Path.GetFileNameWithoutExtension(_curBsdPath ?? "level") + ".obj";

            using (var dlg = new SaveFileDialog { FileName = def, Filter = "Wavefront OBJ|*.obj" })
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
                try
                {
                    string baseName = Path.GetFileNameWithoutExtension(dlg.FileName);
                    if (_model != null)
                        ObjExporter.Export(_model, _texture, dlg.FileName, baseName);
                    else
                        ObjExporter.ExportLevel(_level, dlg.FileName, baseName);
                    _status.Text = "  Экспортировано: " + dlg.FileName;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "Ошибка экспорта", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        void ExportAllTextures()
        {
            if (_archives.Count == 0) return;
            using (var dlg = new FolderBrowserDialog { Description = "Куда сохранить PNG-текстуры" })
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
                string outDir = Path.Combine(dlg.SelectedPath, "textures");
                Directory.CreateDirectory(outDir);
                int ok = 0, fail = 0;
                foreach (var a in _archives)
                    foreach (var e in a.Entries)
                    {
                        if (e.Extension != "tim") continue;
                        try
                        {
                            byte[] d = a.ReadEntry(e);
                            if (!TimReader.IsTim(d)) { fail++; continue; }
                            var tim = TimReader.Read(d);
                            string sub = Path.GetFileNameWithoutExtension(a.FilePath);
                            Directory.CreateDirectory(Path.Combine(outDir, sub));
                            using (var bmp = tim.ToBitmap())
                                bmp.Save(Path.Combine(outDir, sub, Path.GetFileNameWithoutExtension(e.FileName) + ".png"), ImageFormat.Png);
                            ok++;
                        }
                        catch { fail++; }
                    }
                _status.Text = $"  Экспортировано {ok} текстур в {outDir}" + (fail > 0 ? $", ошибок {fail}" : "");
                MessageBox.Show($"Экспортировано {ok} текстур.\nОшибок: {fail}\n\n{outDir}", "Готово",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }
}
