using System.Text;

namespace MHCommander;

/// <summary>
/// F3 - a read-only look at a file. A picture is shown as a picture, text as text,
/// anything else as hex; I, A and H switch between them. Opened on a picture, the arrows
/// step to the previous and next picture of the panel, in the panel's order. The encoding is worked out from the bytes (a BOM, then
/// strict UTF-8, then the system ANSI page - which is what a Czech text file from the
/// nineties is in), Ctrl+F finds, W wraps.
/// </summary>
internal sealed class ViewerForm : ThemedForm
{
    private const int MaxTextBytes = 16 * 1024 * 1024;   // text is shown as is
    private const int MaxHexBytes = 1024 * 1024;         // a hex dump is four times its bytes

    private readonly TextBox _box;
    private readonly RichTextBox _doc;
    private readonly Panel _docHost;
    private PreviewResult? _preview;
    private string? _previewError;
    private readonly ImageView _picture;
    private Image? _image;
    private string _imageInfo = string.Empty;
    private string? _imageProblem;
    private string? _storeUrl;
    private readonly Label _info;
    private readonly Panel _findBar;
    private readonly TextBox _findBox;

    private string _path;
    private readonly IReadOnlyList<string> _pictures;
    private int _index;

    // Stepping: the current picture and its two neighbours stay decoded, so an arrow shows
    // the next one at once; the neighbours are decoded in the background, each with a
    // small preview for the side strips. Touched only on the UI thread.
    private readonly Dictionary<string, PictureDecoder.Result> _decoded = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Bitmap?> _thumbs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _loading = new(StringComparer.OrdinalIgnoreCase);
    private bool _closed;
    private byte[] _bytes = Array.Empty<byte>();
    private long _length;
    private bool _hex;
    private string _encodingName = string.Empty;

    /// <param name="pictures">The pictures of the panel in its order, <paramref name="path"/> among
    /// them - what the arrows step through. Null or one item: no stepping.</param>
    public ViewerForm(string path, IReadOnlyList<string>? pictures = null)
    {
        _path = path;
        _pictures = pictures ?? Array.Empty<string>();
        _index = IndexOf(_pictures, path);
        Size = new Size(900, 640);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Surface;
        KeyPreview = true;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AppIcon.Apply(this);

        _box = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            BackColor = Theme.Surface,
            ForeColor = Theme.SurfaceText,
            BorderStyle = BorderStyle.None,
            Font = Theme.MonoFont,
            HideSelection = false
        };

        _info = new Label
        {
            Dock = DockStyle.Bottom,
            Height = Theme.SmallFont.Height + 8,
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Theme.SurfaceAlt,
            ForeColor = Theme.SurfaceDim,
            Font = Theme.SmallFont,
            Padding = new Padding(8, 0, 8, 0)
        };

        // the find bar sits above the text and only appears on Ctrl+F
        _findBox = new TextBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.UiFont,
            BackColor = Theme.Surface,
            ForeColor = Theme.SurfaceText
        };
        _findBox.KeyDown += OnFindKey;

        var findLabel = new Label
        {
            Text = "Find:",
            Dock = DockStyle.Left,
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Theme.SurfaceDim,
            Font = Theme.UiFont,
            Padding = new Padding(0, 3, 6, 0)
        };

        _findBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = _findBox.PreferredHeight + 8,
            BackColor = Theme.SurfaceAlt,
            Padding = new Padding(8, 4, 8, 4),
            Visible = false
        };
        _findBar.Controls.Add(_findBox);
        _findBar.Controls.Add(findLabel);

        // the formatted view (D): documents, program and certificate facts, indented JSON and XML
        _doc = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            DetectUrls = false,
            HideSelection = false,
            ScrollBars = RichTextBoxScrollBars.Both,
            BackColor = Theme.Surface,
            ForeColor = Theme.SurfaceText
        };
        Chrome.ThemeScrollBars(_doc);
        Chrome.ThemeScrollBars(_box);
        _docHost = new Panel { Dock = DockStyle.Fill, Visible = false, BackColor = Theme.Surface, Padding = new Padding(16, 10, 8, 0) };
        _docHost.Controls.Add(_doc);

        _picture = new ImageView { Dock = DockStyle.Fill, Visible = false, Font = Theme.UiFont };
        _picture.StepRequested += delta => Step(_index + delta);

        Controls.Add(_box);
        Controls.Add(_docHost);
        Controls.Add(_picture);
        Controls.Add(_findBar);
        Controls.Add(_info);
    }

    /// <summary>
    /// The first file is read once the window has its handle - the reading thread hands its
    /// result back through BeginInvoke, which needs one, and a quick result would otherwise
    /// be lost and the view stay at "Reading".
    /// </summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Load_();
    }

    /// <summary>The file the viewer shows now - after the arrows, not necessarily the one it was opened on.</summary>
    public string CurrentPath => _path;

    private bool CanStep => _pictures.Count > 1 && _index >= 0;

    private static int IndexOf(IReadOnlyList<string> list, string path)
    {
        for (var i = 0; i < list.Count; i++)
            if (string.Equals(list[i], path, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>Goes to another picture of the list; the ends do not wrap round.</summary>
    private void Step(int to)
    {
        if (!CanStep) return;
        to = Math.Max(0, Math.Min(to, _pictures.Count - 1));
        if (to == _index) return;
        _index = to;
        _path = _pictures[to];
        Load_();
    }

    /// <summary>What the reading thread found out about a file - applied on the UI thread.</summary>
    private sealed class Loaded
    {
        public long Length;
        public PictureDecoder.Result? Picture;
        public PreviewResult? Preview;
        public string? PreviewError;
        public byte[]? Bytes;
        public string? Error;

        public void Dispose()
        {
            Picture?.Image?.Dispose();
            Preview?.Image?.Dispose();
        }
    }

    /// <summary>Bumped by every load - a result for an older one is thrown away.</summary>
    private int _loadGeneration;

    /// <summary>
    /// Shows the file at <see cref="_path"/>. The reading and decoding run on their own
    /// thread - a huge file or a slow network drive must not freeze the window, and Esc
    /// has to close it at any time. Meanwhile the view says it is reading. A picture that
    /// is already decoded (the arrows to a neighbour) is shown at once.
    /// </summary>
    private void Load_()
    {
        var generation = ++_loadGeneration;
        Text = "View - " + Path.GetFileName(_path);
        _picture.Image = null;
        _image = null;   // owned by _decoded, which disposes it
        _imageProblem = null;
        _storeUrl = null;
        _preview = null;
        _previewError = null;
        _bytes = Array.Empty<byte>();

        if (_decoded.TryGetValue(_path, out var cached))
        {
            try { _length = new FileInfo(LongPath.Prefix(_path)).Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
            ApplyPicture(cached);
            return;
        }

        // the reading state: the picture area with a word in the middle, strips already there
        _picture.Message = "Reading " + Path.GetFileName(_path) + " ...";
        _picture.Visible = true;
        _box.Visible = false;
        _docHost.Visible = false;
        _picture.Gallery = CanStep;
        UpdateNeighbours();
        _info.ForeColor = Theme.SurfaceDim;
        _info.Text = "Reading ...  -  Esc close";

        var path = _path;
        var thumbSize = ThumbPixels;
        var worker = new Thread(() =>
        {
            // a raw thread: anything that escapes here ends the whole program, copies in the
            // background included - so nothing escapes, it becomes the message in the window
            Loaded loaded;
            Bitmap? thumb = null;
            try
            {
                loaded = Read(path);
                if (loaded.Picture?.Image != null) thumb = MakeThumb(loaded.Picture.Image, thumbSize);
            }
            catch (Exception ex)
            {
                loaded = new Loaded { Error = ex.Message };
            }
            try { BeginInvoke(new Action(() => Apply(generation, path, loaded, thumb))); }
            catch (InvalidOperationException) { loaded.Dispose(); thumb?.Dispose(); }   // the window is gone
        }) { IsBackground = true, Name = "Viewer read" };
        worker.SetApartmentState(ApartmentState.STA);   // WIC through WPF wants one
        worker.Start();
    }

    /// <summary>The reading itself, off the UI thread: a picture, a formatted view, or the first bytes for text and hex.</summary>
    private static Loaded Read(string path)
    {
        var loaded = new Loaded();
        try
        {
            loaded.Length = new FileInfo(LongPath.Prefix(path)).Length;
            if (ImageView.IsPictureName(path))
            {
                loaded.Picture = PictureDecoder.FromFile(path);
                return loaded;
            }
            if (Previews.Handles(path))
            {
                try
                {
                    loaded.Preview = Previews.Build(path, loaded.Length);
                    return loaded;
                }
                catch (Exception ex)
                {
                    // out of memory too: once the stack is unwound the memory is free again
                    loaded.PreviewError = ex.Message;
                }
            }
            loaded.Bytes = ReadHead(path, MaxTextBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            loaded.Error = ex.Message;
        }
        return loaded;
    }

    private void Apply(int generation, string path, Loaded loaded, Bitmap? thumb)
    {
        if (_closed || generation != _loadGeneration)
        {
            loaded.Dispose();
            thumb?.Dispose();
            return;
        }
        _length = loaded.Length;

        if (loaded.Error != null)
        {
            if (CanStep)
            {
                // stay a picture view, or the arrows would stop working on a file that vanished
                _imageProblem = loaded.Error;
                _imageInfo = "Could not read the file";
                ShowPicture();
                return;
            }
            _picture.Visible = false;
            _docHost.Visible = false;
            _box.Visible = true;
            _box.Text = loaded.Error;
            _info.Text = "Could not read the file";
            _info.ForeColor = Theme.MarkText;
            _box.Focus();
            return;
        }

        if (loaded.Picture != null)
        {
            if (_decoded.TryGetValue(path, out var already))
            {
                // the neighbour decode got there first - keep that one
                loaded.Dispose();
                thumb?.Dispose();
                ApplyPicture(already);
                return;
            }
            _decoded[path] = loaded.Picture;
            if (_thumbs.TryGetValue(path, out var old)) old?.Dispose();
            _thumbs[path] = thumb;
            ApplyPicture(loaded.Picture);
            return;
        }

        if (loaded.Preview != null)
        {
            _preview = loaded.Preview;
            ShowPreview();
            return;
        }

        _previewError = loaded.PreviewError;
        _bytes = loaded.Bytes ?? Array.Empty<byte>();
        _hex = LooksBinary(_bytes);
        Render();
        _box.Focus();   // the reading state had it on the picture area, which is hidden now
    }

    private void ApplyPicture(PictureDecoder.Result result)
    {
        _image = result.Image;
        _imageProblem = result.Problem;
        _storeUrl = result.StoreUrl;
        _imageInfo = _image != null
            ? string.Format(System.Globalization.CultureInfo.CurrentCulture,
                "{0} x {1} px  -  {2}  -  {3}", result.Original.Width > 0 ? result.Original.Width : _image.Width,
                result.Original.Height > 0 ? result.Original.Height : _image.Height, result.Format, Format.Bytes(_length))
            : string.Format(System.Globalization.CultureInfo.CurrentCulture,
                "{0}  -  {1}  -  cannot be shown", result.Format, Format.Bytes(_length));
        ShowPicture();
    }

    /// <summary>The formatted view of a document, program, certificate, font, JSON or XML.</summary>
    private void ShowPreview()
    {
        if (_preview!.Image != null)
        {
            // owned by _decoded like any picture, so it is disposed with the rest
            _decoded[_path] = new PictureDecoder.Result { Image = _preview.Image, Format = _preview.Kind };
            _image = _preview.Image;
            _imageInfo = PreviewInfo();
            ShowPicture();
            return;
        }

        var paper = _preview.Paper;
        _doc.BackColor = _docHost.BackColor = paper ? Color.White : Theme.Surface;
        _doc.ForeColor = paper ? Color.Black : Theme.SurfaceText;
        _doc.WordWrap = !_preview.Mono;
        _doc.Rtf = _preview.Rtf;
        if (!paper)
        {
            // the RTF has no colours of its own - paint it in the theme
            _doc.SelectAll();
            _doc.SelectionColor = Theme.SurfaceText;
        }
        _doc.Select(0, 0);
        ShowDocument();
    }

    private string PreviewInfo()
    {
        var summary = _preview!.Summary.Length > 0 ? $"  -  {_preview.Summary}" : string.Empty;
        return $"{_preview.Kind}{summary}  -  {Format.Bytes(_length)}";
    }

    private void ShowDocument()
    {
        _picture.Visible = false;
        _box.Visible = false;
        _docHost.Visible = true;
        _info.ForeColor = Theme.SurfaceDim;
        _info.Text = $"{PreviewInfo()}  -  Ctrl+F find, W wrap, A text, H hex, Esc close";
        _doc.Focus();
    }

    /// <summary>The text control on screen - the plain one for text and hex, the rich one for the formatted view.</summary>
    private TextBoxBase ShownText => _docHost.Visible ? _doc : _box;

    private bool HasPicture => ImageView.IsPictureName(_path) || _preview?.Image != null;

    /// <summary>The bytes for text and hex are read only when they are asked for - a gallery of photos never needs them.</summary>
    private void EnsureBytes()
    {
        if (_bytes.Length > 0 || _length == 0) return;
        try
        {
            _bytes = ReadHead(_path, MaxTextBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // the stick was pulled or the file is gone since the picture was shown
            _bytes = Encoding.UTF8.GetBytes("Cannot read the file: " + ex.Message);
        }
        _hex = LooksBinary(_bytes);
    }

    private void ShowPicture()
    {
        _picture.Image = _image;
        _picture.Message = _image == null ? _imageProblem : null;
        _picture.Visible = true;
        _box.Visible = false;
        _docHost.Visible = false;
        _findBar.Visible = false;
        _info.ForeColor = _image == null ? Theme.Alarm : Theme.SurfaceDim;
        var where = CanStep ? $"{_index + 1} / {_pictures.Count}  -  " : string.Empty;
        var keys = CanStep ? "Left / Right previous, next  -  " : string.Empty;
        var fit = _image != null ? "  -  shrunk to fit, never enlarged" : string.Empty;
        var formatted = _preview?.Image != null ? string.Empty : "A text, ";
        _info.Text = $"{where}{_imageInfo}{fit}  -  {keys}{formatted}H hex, Esc close";
        _picture.Gallery = CanStep;
        UpdateNeighbours();
        _picture.Focus();
    }

    private int ThumbPixels => _picture.LogicalToDeviceUnits(ImageView.ThumbSize);

    private string? PathAt(int index) => CanStep && index >= 0 && index < _pictures.Count ? _pictures[index] : null;

    /// <summary>
    /// Fills the side strips, drops what is no longer next to the current picture and
    /// starts decoding the neighbours that are not decoded yet.
    /// </summary>
    private void UpdateNeighbours()
    {
        if (!CanStep) return;
        var previous = PathAt(_index - 1);
        var next = PathAt(_index + 1);
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { _path };
        if (previous != null) keep.Add(previous);
        if (next != null) keep.Add(next);

        foreach (var gone in _decoded.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            _decoded[gone].Image?.Dispose();
            _decoded.Remove(gone);
        }
        foreach (var gone in _thumbs.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            _thumbs[gone]?.Dispose();
            _thumbs.Remove(gone);
        }

        _picture.Previous = previous != null ? NeighbourOf(previous) : null;
        _picture.Next = next != null ? NeighbourOf(next) : null;
        if (next != null) DecodeInBackground(next);       // forward is the usual way, so first
        if (previous != null) DecodeInBackground(previous);
    }

    private ImageView.Neighbour NeighbourOf(string path)
    {
        _thumbs.TryGetValue(path, out var thumb);
        var done = _decoded.TryGetValue(path, out var result);
        return new ImageView.Neighbour
        {
            Name = Path.GetFileName(path),
            Thumb = thumb,
            Pending = !done,
            Failed = done && result!.Image == null
        };
    }

    /// <summary>
    /// Reads and decodes a neighbour on its own STA thread - WIC through WPF wants one -
    /// and hands the result back to the UI thread. A result nobody wants any more by then
    /// (the viewer moved on or closed) is thrown away.
    /// </summary>
    private void DecodeInBackground(string path)
    {
        if (_decoded.ContainsKey(path) || _loading.Contains(path)) return;
        _loading.Add(path);
        var thumbSize = ThumbPixels;
        var worker = new Thread(() =>
        {
            PictureDecoder.Result result;
            Bitmap? thumb;
            try
            {
                result = PictureDecoder.FromFile(path);
                thumb = result.Image != null ? MakeThumb(result.Image, thumbSize) : null;
            }
            catch (Exception) { return; }   // a neighbour's preview is not worth the program
            try { BeginInvoke(new Action(() => Decoded(path, result, thumb))); }
            catch (InvalidOperationException) { result.Image?.Dispose(); thumb?.Dispose(); }   // the window is gone
        }) { IsBackground = true, Name = "Viewer decode" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    private void Decoded(string path, PictureDecoder.Result result, Bitmap? thumb)
    {
        _loading.Remove(path);
        var wanted = string.Equals(path, PathAt(_index - 1), StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(path, PathAt(_index + 1), StringComparison.OrdinalIgnoreCase);
        if (_closed || !wanted || _decoded.ContainsKey(path))
        {
            result.Image?.Dispose();
            thumb?.Dispose();
            return;
        }
        _decoded[path] = result;
        if (_thumbs.TryGetValue(path, out var old)) old?.Dispose();
        _thumbs[path] = thumb;
        UpdateNeighbours();
    }

    /// <summary>A small copy for a side strip, the longer side <paramref name="size"/> pixels at most.</summary>
    private static Bitmap MakeThumb(Image image, int size)
    {
        var scale = Math.Min(1.0, (double)size / Math.Max(image.Width, image.Height));
        var w = Math.Max(1, (int)Math.Round(image.Width * scale));
        var h = Math.Max(1, (int)Math.Round(image.Height * scale));
        var thumb = new Bitmap(w, h);
        using var g = Graphics.FromImage(thumb);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        g.DrawImage(image, new Rectangle(0, 0, w, h));
        return thumb;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closed = true;
            _picture.Image = null;
            _picture.Previous = null;
            _picture.Next = null;
            foreach (var r in _decoded.Values) r.Image?.Dispose();
            foreach (var t in _thumbs.Values) t?.Dispose();
            _decoded.Clear();
            _thumbs.Clear();
            _bytes = Array.Empty<byte>();
            // a big file leaves hundreds of MB of arrays behind; give them back now, not at some later collection
            GC.Collect();
        }
        base.Dispose(disposing);
    }

    /// <summary>Puts the bytes on screen in the current mode and says what was decided about them.</summary>
    private void Render()
    {
        EnsureBytes();
        _picture.Visible = false;
        _docHost.Visible = false;
        _box.Visible = true;
        string text;
        long shown;
        if (_hex)
        {
            shown = Math.Min(_bytes.Length, MaxHexBytes);
            text = Hex(_bytes, (int)shown);
            _encodingName = "hex";
        }
        else
        {
            shown = _bytes.Length;
            text = Decode(_bytes, out _encodingName);
        }

        _box.Text = text;
        _box.Select(0, 0);

        var note = shown < _length ? $"  -  showing the first {Format.Bytes(shown)}" : string.Empty;
        var back = HasPicture ? ", I picture" : _preview?.Rtf != null ? ", D formatted" : string.Empty;
        _info.ForeColor = _previewError != null ? Theme.Alarm : Theme.SurfaceDim;
        var failed = _previewError != null ? $"  -  no formatted view: {_previewError}" : string.Empty;
        _info.Text = $"{Format.Bytes(_length)}  -  {_encodingName}{note}{failed}  -  Ctrl+F find, F3 next, W wrap, A text, H hex{back}, Esc close";
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _box.Select(0, 0);   // otherwise the whole file opens highlighted
        if (_picture.Visible) _picture.Focus();
        else if (_docHost.Visible) _doc.Focus();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            // Esc closes the find bar first, the window second
            if (_findBar.Visible && _findBox.Focused) { _findBar.Visible = false; ShownText.Focus(); return true; }
            Close();
            return true;
        }

        // a picture on screen: stepping and the switches to the other modes
        if (_picture.Visible)
        {
            switch (keyData)
            {
                case Keys.H: EnsureBytes(); _hex = true; Render(); _box.Focus(); return true;
                case Keys.A when _preview?.Image == null: EnsureBytes(); _hex = false; Render(); _box.Focus(); return true;
                case Keys.Right or Keys.Down or Keys.PageDown or Keys.Space when CanStep: Step(_index + 1); return true;
                case Keys.Left or Keys.Up or Keys.PageUp or Keys.Back when CanStep: Step(_index - 1); return true;
                case Keys.Home when CanStep: Step(0); return true;
                case Keys.End when CanStep: Step(_pictures.Count - 1); return true;
                case Keys.S when _storeUrl != null: OpenStore(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        switch (keyData)
        {
            case Keys.Control | Keys.F:
                _findBar.Visible = true;
                _findBox.Focus();
                _findBox.SelectAll();
                return true;
            case Keys.F3:
                FindNext(forward: true);
                return true;
            case Keys.Shift | Keys.F3:
                FindNext(forward: false);
                return true;
        }

        // single letters only while the text itself has the focus, not the find box
        if (!_findBox.Focused)
        {
            switch (keyData)
            {
                case Keys.W:
                    ToggleWrap();
                    return true;
                case Keys.I when HasPicture:
                    ShowPicture();
                    return true;
                case Keys.D when _preview?.Rtf != null && !_docHost.Visible:
                    ShowDocument();
                    return true;
                case Keys.A when _hex || _docHost.Visible:
                    EnsureBytes();
                    _hex = false;
                    Render();
                    _box.Focus();
                    return true;
                case Keys.H when !_hex || _docHost.Visible:
                    EnsureBytes();
                    _hex = true;
                    Render();
                    _box.Focus();
                    return true;
            }
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void OpenStore()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_storeUrl!) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _info.ForeColor = Theme.Alarm;
            _info.Text = "Could not open the Microsoft Store: " + ex.Message;
        }
    }

    private void ToggleWrap()
    {
        if (_docHost.Visible) { _doc.WordWrap = !_doc.WordWrap; return; }
        // a wrapped TextBox must lose the horizontal bar or it keeps its width
        var wrap = !_box.WordWrap;
        _box.ScrollBars = wrap ? ScrollBars.Vertical : ScrollBars.Both;
        _box.WordWrap = wrap;
    }

    private void OnFindKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.Handled = e.SuppressKeyPress = true;
            FindNext(forward: !e.Shift);
        }
    }

    /// <summary>The next (or previous) hit from the cursor, wrapping round the end; the info line says when there is none.</summary>
    private void FindNext(bool forward)
    {
        var needle = _findBox.Text;
        if (needle.Length == 0) { _findBar.Visible = true; _findBox.Focus(); return; }

        var box = ShownText;
        var hay = box.Text;
        int at;
        if (forward)
        {
            // a hit standing right at the caret counts; after a hit the search moves on by one
            var from = box.SelectionLength > 0 ? box.SelectionStart + 1 : box.SelectionStart;
            at = from < hay.Length ? hay.IndexOf(needle, from, StringComparison.OrdinalIgnoreCase) : -1;
            if (at < 0) at = hay.IndexOf(needle, 0, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            var from = box.SelectionStart - 1;
            at = from >= 0 ? hay.LastIndexOf(needle, from, StringComparison.OrdinalIgnoreCase) : -1;
            if (at < 0) at = hay.LastIndexOf(needle, StringComparison.OrdinalIgnoreCase);
        }

        if (at < 0)
        {
            _info.ForeColor = Theme.Alarm;
            _info.Text = $"\"{needle}\" not found";
            return;
        }

        box.Select(at, needle.Length);
        box.ScrollToCaret();
        _info.ForeColor = Theme.SurfaceDim;
        _info.Text = $"Found at {at:N0}  -  F3 next, Shift+F3 previous";
    }

    private static byte[] ReadHead(string path, int max)
    {
        using var stream = new FileStream(LongPath.Prefix(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buffer = new byte[(int)Math.Min(max, stream.Length)];
        var read = 0;
        while (read < buffer.Length)
        {
            var got = stream.Read(buffer, read, buffer.Length - read);
            if (got <= 0) break;
            read += got;
        }
        return buffer;
    }

    /// <summary>A NUL in the first 4 kB means binary - unless the file is UTF-16, which is full of them.</summary>
    private static bool LooksBinary(byte[] data)
    {
        if (data.Length >= 2 && ((data[0] == 0xFF && data[1] == 0xFE) || (data[0] == 0xFE && data[1] == 0xFF))) return false;
        if (LooksUtf16(data)) return false;

        var limit = Math.Min(data.Length, 4096);
        for (var i = 0; i < limit; i++)
            if (data[i] == 0) return true;
        return false;
    }

    /// <summary>UTF-16 LE without a BOM: ASCII text has a zero in every odd byte.</summary>
    private static bool LooksUtf16(byte[] data)
    {
        var limit = Math.Min(data.Length, 4096) & ~1;
        if (limit < 8) return false;
        var zerosOdd = 0;
        var zerosEven = 0;
        for (var i = 0; i < limit; i += 2)
        {
            if (data[i] == 0) zerosEven++;
            if (data[i + 1] == 0) zerosOdd++;
        }
        var pairs = limit / 2;
        return zerosOdd > pairs * 3 / 10 && zerosEven < pairs / 20;
    }

    /// <summary>
    /// A BOM decides; without one strict UTF-8 gets the first go, and if the bytes are not
    /// valid UTF-8 they are taken as the system ANSI page - Windows-1250 here - which is
    /// where the accented letters of an old text file come out right.
    /// </summary>
    private static string Decode(byte[] data, out string name)
    {
        Encoding encoding;
        var skip = 0;

        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) { encoding = Encoding.UTF8; skip = 3; name = "UTF-8 with BOM"; }
        else if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE) { encoding = Encoding.Unicode; skip = 2; name = "UTF-16 LE"; }
        else if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF) { encoding = Encoding.BigEndianUnicode; skip = 2; name = "UTF-16 BE"; }
        else if (LooksUtf16(data)) { encoding = Encoding.Unicode; name = "UTF-16 LE (no BOM)"; }
        else
        {
            try
            {
                // A file cut at the 16 MB limit may end in the middle of a character. Not
                // flushed, the decoder leaves that tail alone; flushed, it threw and the
                // whole text was shown as ANSI.
                var decoder = new UTF8Encoding(false, true).GetDecoder();
                var whole = data.Length < MaxTextBytes;
                var chars = new char[decoder.GetCharCount(data, 0, data.Length, whole)];
                var made = decoder.GetChars(data, 0, data.Length, chars, 0, whole);
                var text = new string(chars, 0, made);
                name = "UTF-8";
                return Normalise(text);
            }
            catch (DecoderFallbackException)
            {
                encoding = Encoding.Default;
                name = $"ANSI ({encoding.WebName})";
            }
        }

        return Normalise(encoding.GetString(data, skip, data.Length - skip));
    }

    private static string Normalise(string text) =>
        // a NUL ends the text for the edit control - everything after it would be missing
        text.Replace('\0', ' ').Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", Environment.NewLine);

    private static string Hex(byte[] data, int count)
    {
        var sb = new StringBuilder(count * 4 + 64);
        for (var offset = 0; offset < count; offset += 16)
        {
            var lineLen = Math.Min(16, count - offset);
            sb.Append(offset.ToString("X8")).Append("  ");
            for (var i = 0; i < 16; i++)
                sb.Append(i < lineLen ? data[offset + i].ToString("X2") : "  ").Append(' ');
            sb.Append(' ');
            for (var i = 0; i < lineLen; i++)
            {
                var b = data[offset + i];
                sb.Append(b >= 32 && b < 127 ? (char)b : '.');
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }
}
