using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using NingLauncher.Services;

namespace NingLauncher.Views
{
    public partial class SkinViewer : UserControl
    {
        private const double BaseScale = 0.35;

        private readonly Model3DGroup _characterGroup = new();
        private readonly AxisAngleRotation3D _bodyRotation = new(new Vector3D(0, 1, 0), 0);

        private readonly AxisAngleRotation3D _rightArmRotation = new(new Vector3D(1, 0, 0), 0);
        private readonly AxisAngleRotation3D _leftArmRotation = new(new Vector3D(1, 0, 0), 0);
        private readonly AxisAngleRotation3D _rightLegRotation = new(new Vector3D(1, 0, 0), 0);
        private readonly AxisAngleRotation3D _leftLegRotation = new(new Vector3D(1, 0, 0), 0);
        private readonly AxisAngleRotation3D _capeRotation = new(new Vector3D(1, 0, 0), 0);

        private readonly TranslateTransform3D _bob = new(0, 0, 0);

        private string? _loadedKey;   // какой скин уже построен
        private string? _loadingKey;  // какой скин сейчас грузится

        // Состояние модели (нужно для пересборки при смене режима "скин/голова").
        private Brush? _skinBrush;
        private BitmapSource? _skinBitmap;
        private bool _slim;
        private bool _legacy;
        private byte[]? _capePng;
        private string _displayMode = "skin";

        // Пиксели активной текстуры (скин или плащ) для построения геометрии по текселям.
        private byte[]? _activePixels;
        private int _activeW;
        private int _activeH;

        // Настройки отображения.
        private double _characterSize = 0.6;
        private bool _walkEnabled = true;
        private double _walkSpeed = 1.0;
        private bool _rotateEnabled = true;
        private double _rotateSpeed = 8.0;

        private bool _active = true;
        private bool _animating;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private double _userAngle;

        private bool _dragging;
        private Point _lastDrag;

        // Смещение UV и «раздутие» для внешних слоёв (шапка/куртка/рукава/штаны).
        private double _uvOffsetX, _uvOffsetY;
        private double _inflate = 1.0;
        private double _textureHeight = 64;

        public SkinViewer()
        {
            InitializeComponent();
            SetupScene();

            Cursor = Cursors.Hand;
            MouseLeftButtonDown += OnMouseDown;
            MouseMove += OnMouseMove;
            MouseLeftButtonUp += OnMouseUp;
            LostMouseCapture += (_, _) => _dragging = false;

            Loaded += (_, _) => UpdateAnimation();
            Unloaded += (_, _) => StopAnimation();
        }

        private void SetupScene()
        {
            Viewport.Children.Clear();

            // 1. Свет. Раньше суммарная яркость доходила до ~1.4 и «выжигала»
            // цвета скина — из-за этого терялись детали текстуры.
            var lightGroup = new Model3DGroup();
            lightGroup.Children.Add(new AmbientLight(Color.FromRgb(150, 150, 150)));
            lightGroup.Children.Add(new DirectionalLight(Color.FromRgb(140, 140, 140), new Vector3D(-1, -1, -1)));
            lightGroup.Children.Add(new DirectionalLight(Color.FromRgb(60, 60, 60), new Vector3D(1, 1, 1)));
            Viewport.Children.Add(new ModelVisual3D { Content = lightGroup });

            // 2. Контейнер для модели
            var modelVisual = new ModelVisual3D();
            var transformGroup = new Transform3DGroup();

            transformGroup.Children.Add(new ScaleTransform3D(BaseScale, BaseScale, BaseScale));
            transformGroup.Children.Add(new RotateTransform3D(_bodyRotation));
            transformGroup.Children.Add(_bob);

            modelVisual.Transform = transformGroup;
            modelVisual.Content = _characterGroup;
            Viewport.Children.Add(modelVisual);

            // 3. Камера (положение зависит от размера и режима — см. ApplyCamera).
            ApplyCamera();

            _rightArmRotation.Angle = 0;
            _leftArmRotation.Angle = 0;
            _rightLegRotation.Angle = 0;
            _leftLegRotation.Angle = 0;
            _capeRotation.Angle = 8;
        }

        /// <summary>
        /// Настраивает отображение: режим (skin/card/head), анимации, их скорости и размер.
        /// Вызывается главной страницей при каждой смене настроек.
        /// </summary>
        public void Configure(string? display, bool walk, double walkSpeed, bool rotate, double rotateSpeed, double size)
        {
            string mode = string.IsNullOrWhiteSpace(display) ? "skin" : display!;
            bool rebuild = !string.Equals(mode, _displayMode, StringComparison.OrdinalIgnoreCase);

            _displayMode = mode;
            // У головы нет рук/ног — ходьба ей не нужна, остаётся только вращение.
            _walkEnabled = walk && !string.Equals(mode, "head", StringComparison.OrdinalIgnoreCase);
            _walkSpeed = Math.Clamp(walkSpeed <= 0 ? 1.0 : walkSpeed, 0.1, 5.0);
            _rotateEnabled = rotate;
            _rotateSpeed = Math.Clamp(rotateSpeed, 0, 120);
            _characterSize = Math.Clamp(size <= 0 ? 0.6 : size, 0.25, 1.0);

            if (rebuild) Rebuild();
            else ApplyCamera();

            UpdateAnimation();
        }

        /// <summary>Включает/выключает анимацию (например, когда показывается карточка).</summary>
        public void SetActive(bool active)
        {
            _active = active;
            UpdateAnimation();
        }

        private void UpdateAnimation()
        {
            bool need = _active && IsLoaded && (_walkEnabled || _rotateEnabled);
            if (need) StartAnimation();
            else StopAnimation();
        }

        private void StartAnimation()
        {
            if (_animating) return;
            _animating = true;
            _clock.Restart();
            CompositionTarget.Rendering += OnFrame;
        }

        private void StopAnimation()
        {
            if (!_animating) return;
            _animating = false;
            CompositionTarget.Rendering -= OnFrame;

            ResetPose();
            _bodyRotation.Angle = _userAngle;
        }

        private void ResetPose()
        {
            _rightArmRotation.Angle = 0;
            _leftArmRotation.Angle = 0;
            _rightLegRotation.Angle = 0;
            _leftLegRotation.Angle = 0;
            _capeRotation.Angle = 8;
            _bob.OffsetY = 0;
        }

        private void OnFrame(object? sender, EventArgs e)
        {
            double t = _clock.Elapsed.TotalSeconds;

            if (_walkEnabled)
            {
                double phase = t * Math.PI * 2 * 1.5 * _walkSpeed;
                double swing = Math.Sin(phase) * 16;

                _rightArmRotation.Angle = swing;
                _leftArmRotation.Angle = -swing;
                _rightLegRotation.Angle = -swing * 0.75;
                _leftLegRotation.Angle = swing * 0.75;

                // Лёгкое покачивание корпуса вверх-вниз.
                _bob.OffsetY = Math.Abs(Math.Cos(phase)) * 0.12;

                // Плащ висит с наклоном назад и только колышется — вперёд не заходит,
                // иначе проходит сквозь тело.
                _capeRotation.Angle = 8 + Math.Sin(phase - 0.6) * 1.2;
            }
            else
            {
                ResetPose();
            }

            _bodyRotation.Angle = _rotateEnabled
                ? _userAngle + t * _rotateSpeed
                : _userAngle;
        }

        private void ApplyCamera()
        {
            const double fov = 40;
            double halfFov = fov * Math.PI / 360.0;

            bool headOnly = _displayMode == "head";
            double modelHeight = (headOnly ? 8.0 : 32.0) * BaseScale;
            double centerY = (headOnly ? 10.0 : -2.0) * BaseScale;

            // Половина глубины модели: ближняя грань всегда ближе к камере,
            // поэтому её и учитываем, иначе при большом размере модель обрезается.
            double depthHalf = (headOnly ? 4.25 : 2.0) * BaseScale;

            double fill = Math.Clamp(_characterSize, 0.25, 1.0);
            double distance = depthHalf + (modelHeight / 2) / Math.Tan(fill * halfFov);

            Camera.FieldOfView = fov;
            Camera.Position = new Point3D(0, centerY, distance);
            Camera.LookDirection = new Vector3D(0, 0, -distance);
            Camera.UpDirection = new Vector3D(0, 1, 0);
        }

        // --- Вращение мышью ---

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            _dragging = true;
            _lastDrag = e.GetPosition(this);
            CaptureMouse();
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;

            var position = e.GetPosition(this);
            _userAngle += (position.X - _lastDrag.X) * 0.6;
            _lastDrag = position;

            if (!_rotateEnabled) _bodyRotation.Angle = _userAngle;
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            _dragging = false;
            ReleaseMouseCapture();
        }

        /// <summary>Загружает скин с официальных серверов Minecraft и строит модель.</summary>
        public async Task LoadSkinAsync(string? uuid, string nick)
        {
            if (string.IsNullOrWhiteSpace(nick))
            {
                ShowPlaceholder();
                return;
            }

            string key = $"{(uuid ?? "").ToLowerInvariant()}|{nick.ToLowerInvariant()}";
            if (key == _loadedKey || key == _loadingKey) return;
            _loadingKey = key;

            try
            {
                var skin = await SkinService.GetSkinAsync(uuid, nick);
                if (skin == null)
                {
                    ShowPlaceholder();
                    return;
                }

                var bmp = Decode(skin.Png, 64);
                if (bmp == null)
                {
                    ShowPlaceholder();
                    return;
                }

                // Скины старого формата — 64x32, без текстур левых конечностей.
                bool legacy = bmp.PixelHeight < 64;
                BuildCharacter(CreateBrush(bmp), skin.Slim, legacy, skin.CapePng);
                _loadedKey = key;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                ShowPlaceholder();
            }
            finally
            {
                if (_loadingKey == key) _loadingKey = null;
            }
        }

        /// <summary>Заглушка, если скин недоступен (нелицензионный ник/нет сети).</summary>
        public void ShowPlaceholder()
        {
            _loadedKey = null;
            BuildCharacter(new SolidColorBrush(Color.FromRgb(0, 170, 170)), slim: false, legacy: false, capePng: null);
        }

        /// <summary>
        /// Показывает скин из локальных байтов (библиотека скинов, предпросмотр перед загрузкой).
        /// Возвращает false, если PNG не является текстурой скина.
        /// </summary>
        public bool LoadSkinFromBytes(byte[] png, bool slim)
        {
            var bmp = Decode(png, 64);
            if (bmp == null)
            {
                ShowPlaceholder();
                return false;
            }

            bool legacy = bmp.PixelHeight < 64;
            BuildCharacter(CreateBrush(bmp), slim, legacy, capePng: null);

            // Сбрасываем ключ, чтобы следующий LoadSkinAsync с тем же ником не считал скин уже загруженным.
            _loadedKey = null;
            _loadingKey = null;
            return true;
        }

        private static BitmapImage? Decode(byte[] png, int width)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = new MemoryStream(png);
                bmp.EndInit();
                bmp.Freeze();

                if (bmp.PixelWidth != width) return null;
                if (bmp.PixelHeight != 64 && bmp.PixelHeight != 32) return null;

                return bmp;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Кисть для 3D-модели. Важно: без Absolute-Viewport WPF растягивает всю
        /// картинку на UV-область каждой грани — тогда на всех частях тела
        /// оказывается один и тот же скин вместо вырезанных областей.
        /// </summary>
        private static ImageBrush CreateBrush(BitmapSource bitmap)
        {
            var brush = new ImageBrush(bitmap)
            {
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, 1, 1),
                ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                Viewbox = new Rect(0, 0, 1, 1),
                Stretch = Stretch.Fill,
                TileMode = TileMode.None,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
            };
            brush.Freeze();
            return brush;
        }

        private void BuildCharacter(Brush textureBrush, bool slim, bool legacy, byte[]? capePng)
        {
            _skinBrush = textureBrush;
            _skinBitmap = (textureBrush as ImageBrush)?.ImageSource as BitmapSource;
            _slim = slim;
            _legacy = legacy;
            _capePng = capePng;
            Rebuild();
        }

        /// <summary>Строит геометрию под текущий режим (скин целиком или только голова).</summary>
        private void Rebuild()
        {
            _characterGroup.Children.Clear();

            if (_skinBrush == null)
            {
                ApplyCamera();
                return;
            }

            _textureHeight = 64;
            var material = new DiffuseMaterial(_skinBrush);
            SetActiveBitmap(_skinBitmap);

            if (_displayMode == "head")
            {
                // Только голова + шапка второго слоя (в скинах 64x32 её нет).
                _characterGroup.Children.Add(CreatePart(CreateHead(material), new Point3D(0, 10, 0), null, 0));
                if (!_legacy)
                    AddOverlayPart(() => CreateHead(material), new Point3D(0, 10, 0), null, 0, 32, 0, 1.06);
            }
            else
            {
                // Тело (8x12x4)
                _characterGroup.Children.Add(CreatePart(CreateBody(material), new Point3D(0, 0, 0), null, 0));

                // Голова (8x8x8)
                _characterGroup.Children.Add(CreatePart(CreateHead(material), new Point3D(0, 10, 0), null, 0));

                // Руки: slim-модель — 3px шириной, классическая — 4px.
                double armOffset = _slim ? 5.5 : 6.0;
                _characterGroup.Children.Add(CreatePart(CreateRightArm(material, _slim), new Point3D(-armOffset, 0, 0), _rightArmRotation, 6));
                _characterGroup.Children.Add(CreatePart(CreateLeftArm(material, _slim, _legacy), new Point3D(armOffset, 0, 0), _leftArmRotation, 6));

                // Ноги (4x12x4). В старых скинах текстуры левой ноги нет — берём правую.
                _characterGroup.Children.Add(CreatePart(CreateRightLeg(material), new Point3D(-2, -12, 0), _rightLegRotation, 6));
                _characterGroup.Children.Add(CreatePart(CreateLeftLeg(material, _legacy), new Point3D(2, -12, 0), _leftLegRotation, 6));

                // Внешние слои: прозрачные пиксели не видны, поэтому рисуем всегда.
                AddOverlays(material, _slim, _legacy);

                // Плащ (если у аккаунта он есть).
                if (_capePng != null) AddCape(_capePng);
            }

            SetActiveBitmap(null);
            ApplyCamera();
        }

        private void AddOverlays(Material material, bool slim, bool legacy)
        {
            // В скинах старого формата 64x32 второго слоя нет вообще:
            // область шапки там не размечена и может быть чёрной.
            if (legacy) return;

            const double inflate = 1.12;
            double armOffset = slim ? 5.5 : 6.0;

            // Шапка (32,0)
            AddOverlayPart(() => CreateHead(material), new Point3D(0, 10, 0), null, 0, 32, 0, inflate);

            AddOverlayPart(() => CreateBody(material), new Point3D(0, 0, 0), null, 0, 0, 16, inflate);
            AddOverlayPart(() => CreateRightArm(material, slim), new Point3D(-armOffset, 0, 0), _rightArmRotation, 6, 0, 16, inflate);
            AddOverlayPart(() => CreateRightLeg(material), new Point3D(-2, -12, 0), _rightLegRotation, 6, 0, 16, inflate);
            AddOverlayPart(() => CreateLeftArm(material, slim, false), new Point3D(armOffset, 0, 0), _leftArmRotation, 6, 16, 0, inflate);
            AddOverlayPart(() => CreateLeftLeg(material, false), new Point3D(2, -12, 0), _leftLegRotation, 6, -16, 0, inflate);
        }

        private void AddOverlayPart(Func<Model3D> factory, Point3D position, AxisAngleRotation3D? rotation,
            double pivotY, double offsetX, double offsetY, double inflate)
        {
            _uvOffsetX = offsetX;
            _uvOffsetY = offsetY;
            _inflate = inflate;

            var part = factory();

            _uvOffsetX = 0;
            _uvOffsetY = 0;
            _inflate = 1.0;

            _characterGroup.Children.Add(CreatePart(part, position, rotation, pivotY));
        }

        private void AddCape(byte[] capePng)
        {
            var bmp = Decode(capePng, 64);
            if (bmp == null || bmp.PixelHeight != 32) return;

            var material = new DiffuseMaterial(CreateBrush(bmp));
            var mesh = new MeshGeometry3D();

            double hw = 5, hh = 8, hd = 0.25;
            _textureHeight = 32;
            SetActiveBitmap(bmp);

            // Наружная сторона (-Z)
            AddFace(mesh, new Point3D(hw, -hh, -hd), new Point3D(hw, hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, -hh, -hd), 1, 1, 11, 17);
            // Внутренняя сторона (+Z)
            AddFace(mesh, new Point3D(-hw, -hh, hd), new Point3D(-hw, hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, -hh, hd), 12, 1, 22, 17);
            // Боковины, верх и низ
            AddFace(mesh, new Point3D(hw, -hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, hh, -hd), new Point3D(hw, -hh, -hd), 11, 1, 12, 17);
            AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, hh, hd), new Point3D(-hw, -hh, hd), 0, 1, 1, 17);
            AddFace(mesh, new Point3D(-hw, hh, hd), new Point3D(-hw, hh, -hd), new Point3D(hw, hh, -hd), new Point3D(hw, hh, hd), 1, 0, 11, 1);
            AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, -hh, hd), new Point3D(hw, -hh, hd), new Point3D(hw, -hh, -hd), 1, 17, 11, 18);

            _textureHeight = 64;
            SetActiveBitmap(null);

            var part = new GeometryModel3D(mesh, material);
            // Отодвигаем от спины, иначе плащ «проваливается» сквозь тело.
            _characterGroup.Children.Add(CreatePart(part, new Point3D(0, -2, -2.7), _capeRotation, 8));
        }

        private Point3D Inflate(Point3D p) =>
            new(p.X * _inflate, p.Y * _inflate, p.Z * _inflate);

        private Model3DGroup CreatePart(Model3D part, Point3D worldPosition, AxisAngleRotation3D? rotation, double pivotY)
        {
            var group = new Model3DGroup();
            group.Children.Add(part);

            var transform = new Transform3DGroup();
            transform.Children.Add(new TranslateTransform3D(0, -pivotY, 0));

            if (rotation != null)
                transform.Children.Add(new RotateTransform3D(rotation));

            transform.Children.Add(new TranslateTransform3D(worldPosition.X, worldPosition.Y + pivotY, worldPosition.Z));

            group.Transform = transform;
            return group;
        }

        /// <summary>
        /// Добавляет грань. Строится по текселям (1 тексель = 1 квад), иначе WPF
        /// растягивает 64x64 текстуру на всю грань и пиксели размываются.
        /// </summary>
        private void AddFace(MeshGeometry3D mesh, Point3D p0, Point3D p1, Point3D p2, Point3D p3, double x1, double y1, double x2, double y2)
        {
            if (_inflate != 1.0)
            {
                p0 = Inflate(p0); p1 = Inflate(p1); p2 = Inflate(p2); p3 = Inflate(p3);
            }

            x1 += _uvOffsetX; x2 += _uvOffsetX;
            y1 += _uvOffsetY; y2 += _uvOffsetY;

            if (_activePixels == null)
            {
                AddQuad(mesh, p0, p1, p2, p3, x1, y1, x2, y2);
                return;
            }

            int ix1 = (int)Math.Round(x1), iy1 = (int)Math.Round(y1);
            int ix2 = (int)Math.Round(x2), iy2 = (int)Math.Round(y2);
            double dw = Math.Max(1, ix2 - ix1);
            double dh = Math.Max(1, iy2 - iy1);

            for (int ty = iy1; ty < iy2; ty++)
            {
                if (ty < 0 || ty >= _activeH) continue;

                for (int tx = ix1; tx < ix2; tx++)
                {
                    if (tx < 0 || tx >= _activeW) continue;
                    if (!IsOpaque(tx, ty)) continue;

                    double s0 = (tx - ix1) / dw;
                    double s1 = (tx + 1 - ix1) / dw;
                    double t0 = (ty - iy1) / dh;
                    double t1 = (ty + 1 - iy1) / dh;

                    var a = PointOnFace(p0, p1, p2, p3, s0, t1);
                    var b = PointOnFace(p0, p1, p2, p3, s0, t0);
                    var c = PointOnFace(p0, p1, p2, p3, s1, t0);
                    var d = PointOnFace(p0, p1, p2, p3, s1, t1);

                    // Все четыре вершины сэмплят ровно центр текселя —
                    // цвет получается чистым, без интерполяции между пикселями.
                    var uv = new Point((tx + 0.5) / 64.0, (ty + 0.5) / _textureHeight);

                    int i = mesh.Positions.Count;
                    mesh.Positions.Add(a); mesh.Positions.Add(b);
                    mesh.Positions.Add(c); mesh.Positions.Add(d);
                    mesh.TextureCoordinates.Add(uv); mesh.TextureCoordinates.Add(uv);
                    mesh.TextureCoordinates.Add(uv); mesh.TextureCoordinates.Add(uv);

                    // Обход против часовой стрелки при взгляде снаружи.
                    mesh.TriangleIndices.Add(i); mesh.TriangleIndices.Add(i + 2); mesh.TriangleIndices.Add(i + 1);
                    mesh.TriangleIndices.Add(i); mesh.TriangleIndices.Add(i + 3); mesh.TriangleIndices.Add(i + 2);
                }
            }
        }

        /// <summary>Одна плоская грань — только для заглушки без текстуры.</summary>
        private void AddQuad(MeshGeometry3D mesh, Point3D p0, Point3D p1, Point3D p2, Point3D p3,
            double x1, double y1, double x2, double y2)
        {
            int i = mesh.Positions.Count;
            mesh.Positions.Add(p0); mesh.Positions.Add(p1); mesh.Positions.Add(p2); mesh.Positions.Add(p3);

            mesh.TextureCoordinates.Add(new Point(x1 / 64.0, y2 / _textureHeight));
            mesh.TextureCoordinates.Add(new Point(x1 / 64.0, y1 / _textureHeight));
            mesh.TextureCoordinates.Add(new Point(x2 / 64.0, y1 / _textureHeight));
            mesh.TextureCoordinates.Add(new Point(x2 / 64.0, y2 / _textureHeight));

            mesh.TriangleIndices.Add(i); mesh.TriangleIndices.Add(i + 2); mesh.TriangleIndices.Add(i + 1);
            mesh.TriangleIndices.Add(i); mesh.TriangleIndices.Add(i + 3); mesh.TriangleIndices.Add(i + 2);
        }

        /// <summary>Точка на грани по нормализованным координатам (s — вправо, t — вниз).</summary>
        private static Point3D PointOnFace(Point3D p0, Point3D p1, Point3D p2, Point3D p3, double s, double t)
        {
            double w0 = (1 - s) * (1 - t); // p1 — левый верх
            double w1 = s * (1 - t);       // p2 — правый верх
            double w2 = s * t;             // p3 — правый низ
            double w3 = (1 - s) * t;       // p0 — левый низ

            return new Point3D(
                p1.X * w0 + p2.X * w1 + p3.X * w2 + p0.X * w3,
                p1.Y * w0 + p2.Y * w1 + p3.Y * w2 + p0.Y * w3,
                p1.Z * w0 + p2.Z * w1 + p3.Z * w2 + p0.Z * w3);
        }

        /// <summary>Кэширует пиксели активной текстуры (скин или плащ) для проверки прозрачности.</summary>
        private void SetActiveBitmap(BitmapSource? bitmap)
        {
            _activePixels = null;
            _activeW = 0;
            _activeH = 0;

            if (bitmap == null) return;

            BitmapSource src = bitmap;
            if (src.Format != PixelFormats.Bgra32 && src.Format != PixelFormats.Pbgra32)
                src = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);

            int stride = src.PixelWidth * 4;
            var data = new byte[stride * src.PixelHeight];
            src.CopyPixels(data, stride, 0);

            _activePixels = data;
            _activeW = src.PixelWidth;
            _activeH = src.PixelHeight;
        }

        private bool IsOpaque(int x, int y)
        {
            if (_activePixels == null) return true;
            if (x < 0 || y < 0 || x >= _activeW || y >= _activeH) return false;
            return _activePixels[(y * _activeW + x) * 4 + 3] >= 16;
        }

        private Model3D CreateHead(Material mat)
        {
            var mesh = new MeshGeometry3D();
            double hw = 4, hh = 4, hd = 4;

            // Front (+Z)
            AddFace(mesh, new Point3D(-hw, -hh, hd), new Point3D(-hw, hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, -hh, hd), 8, 8, 16, 16);
            // Back (-Z)
            AddFace(mesh, new Point3D(hw, -hh, -hd), new Point3D(hw, hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, -hh, -hd), 24, 8, 32, 16);
            // Right (+X)
            AddFace(mesh, new Point3D(hw, -hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, hh, -hd), new Point3D(hw, -hh, -hd), 0, 8, 8, 16);
            // Left (-X)
            AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, hh, hd), new Point3D(-hw, -hh, hd), 16, 8, 24, 16);
            // Top (+Y)
            AddFace(mesh, new Point3D(-hw, hh, hd), new Point3D(-hw, hh, -hd), new Point3D(hw, hh, -hd), new Point3D(hw, hh, hd), 8, 0, 16, 8);
            // Bottom (-Y)
            AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, -hh, hd), new Point3D(hw, -hh, hd), new Point3D(hw, -hh, -hd), 16, 0, 24, 8);

            return new GeometryModel3D(mesh, mat);
        }

        private Model3D CreateBody(Material mat)
        {
            var mesh = new MeshGeometry3D();
            double hw = 4, hh = 6, hd = 2;

            // Front
            AddFace(mesh, new Point3D(-hw, -hh, hd), new Point3D(-hw, hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, -hh, hd), 20, 20, 28, 32);
            // Back
            AddFace(mesh, new Point3D(hw, -hh, -hd), new Point3D(hw, hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, -hh, -hd), 32, 20, 40, 32);
            // Right
            AddFace(mesh, new Point3D(hw, -hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, hh, -hd), new Point3D(hw, -hh, -hd), 16, 20, 20, 32);
            // Left
            AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, hh, hd), new Point3D(-hw, -hh, hd), 28, 20, 32, 32);
            // Top
            AddFace(mesh, new Point3D(-hw, hh, hd), new Point3D(-hw, hh, -hd), new Point3D(hw, hh, -hd), new Point3D(hw, hh, hd), 20, 16, 28, 20);
            // Bottom
            AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, -hh, hd), new Point3D(hw, -hh, hd), new Point3D(hw, -hh, -hd), 28, 16, 36, 20);

            return new GeometryModel3D(mesh, mat);
        }

        private Model3D CreateRightArm(Material mat, bool slim)
        {
            var mesh = new MeshGeometry3D();
            double hw = slim ? 1.5 : 2, hh = 6, hd = 2;

            if (slim)
            {
                // Slim-рука: 3 пикселя в ширину.
                AddFace(mesh, new Point3D(-hw, -hh, hd), new Point3D(-hw, hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, -hh, hd), 44, 20, 47, 32); // Front
                AddFace(mesh, new Point3D(hw, -hh, -hd), new Point3D(hw, hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, -hh, -hd), 51, 20, 54, 32); // Back
                AddFace(mesh, new Point3D(hw, -hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, hh, -hd), new Point3D(hw, -hh, -hd), 40, 20, 44, 32);   // Right
                AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, hh, hd), new Point3D(-hw, -hh, hd), 47, 20, 51, 32); // Left
                AddFace(mesh, new Point3D(-hw, hh, hd), new Point3D(-hw, hh, -hd), new Point3D(hw, hh, -hd), new Point3D(hw, hh, hd), 44, 16, 47, 20);    // Top
                AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, -hh, hd), new Point3D(hw, -hh, hd), new Point3D(hw, -hh, -hd), 47, 16, 50, 20); // Bottom
            }
            else
            {
                AddFace(mesh, new Point3D(-hw, -hh, hd), new Point3D(-hw, hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, -hh, hd), 44, 20, 48, 32); // Front
                AddFace(mesh, new Point3D(hw, -hh, -hd), new Point3D(hw, hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, -hh, -hd), 52, 20, 56, 32); // Back
                AddFace(mesh, new Point3D(hw, -hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, hh, -hd), new Point3D(hw, -hh, -hd), 40, 20, 44, 32);   // Right
                AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, hh, hd), new Point3D(-hw, -hh, hd), 48, 20, 52, 32); // Left
                AddFace(mesh, new Point3D(-hw, hh, hd), new Point3D(-hw, hh, -hd), new Point3D(hw, hh, -hd), new Point3D(hw, hh, hd), 44, 16, 48, 20);    // Top
                AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, -hh, hd), new Point3D(hw, -hh, hd), new Point3D(hw, -hh, -hd), 48, 16, 52, 20); // Bottom
            }

            return new GeometryModel3D(mesh, mat);
        }

        private Model3D CreateLeftArm(Material mat, bool slim, bool legacy)
        {
            var mesh = new MeshGeometry3D();
            double hw = slim ? 1.5 : 2, hh = 6, hd = 2;

            if (legacy)
            {
                // В скинах 64x32 левой руки нет — используем текстуру правой.
                AddFace(mesh, new Point3D(-hw, -hh, hd), new Point3D(-hw, hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, -hh, hd), 44, 20, 48, 32);
                AddFace(mesh, new Point3D(hw, -hh, -hd), new Point3D(hw, hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, -hh, -hd), 52, 20, 56, 32);
                AddFace(mesh, new Point3D(hw, -hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, hh, -hd), new Point3D(hw, -hh, -hd), 40, 20, 44, 32);
                AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, hh, hd), new Point3D(-hw, -hh, hd), 48, 20, 52, 32);
                AddFace(mesh, new Point3D(-hw, hh, hd), new Point3D(-hw, hh, -hd), new Point3D(hw, hh, -hd), new Point3D(hw, hh, hd), 44, 16, 48, 20);
                AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, -hh, hd), new Point3D(hw, -hh, hd), new Point3D(hw, -hh, -hd), 48, 16, 52, 20);
            }
            else if (slim)
            {
                AddFace(mesh, new Point3D(-hw, -hh, hd), new Point3D(-hw, hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, -hh, hd), 36, 52, 39, 64); // Front
                AddFace(mesh, new Point3D(hw, -hh, -hd), new Point3D(hw, hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, -hh, -hd), 43, 52, 46, 64); // Back
                AddFace(mesh, new Point3D(hw, -hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, hh, -hd), new Point3D(hw, -hh, -hd), 32, 52, 36, 64);   // Right
                AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, hh, hd), new Point3D(-hw, -hh, hd), 39, 52, 43, 64); // Left
                AddFace(mesh, new Point3D(-hw, hh, hd), new Point3D(-hw, hh, -hd), new Point3D(hw, hh, -hd), new Point3D(hw, hh, hd), 36, 48, 39, 52);    // Top
                AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, -hh, hd), new Point3D(hw, -hh, hd), new Point3D(hw, -hh, -hd), 39, 48, 42, 52); // Bottom
            }
            else
            {
                AddFace(mesh, new Point3D(-hw, -hh, hd), new Point3D(-hw, hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, -hh, hd), 36, 52, 40, 64); // Front
                AddFace(mesh, new Point3D(hw, -hh, -hd), new Point3D(hw, hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, -hh, -hd), 44, 52, 48, 64); // Back
                AddFace(mesh, new Point3D(hw, -hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, hh, -hd), new Point3D(hw, -hh, -hd), 32, 52, 36, 64);   // Right
                AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, hh, hd), new Point3D(-hw, -hh, hd), 40, 52, 44, 64); // Left
                AddFace(mesh, new Point3D(-hw, hh, hd), new Point3D(-hw, hh, -hd), new Point3D(hw, hh, -hd), new Point3D(hw, hh, hd), 36, 48, 40, 52);    // Top
                AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, -hh, hd), new Point3D(hw, -hh, hd), new Point3D(hw, -hh, -hd), 40, 48, 44, 52); // Bottom
            }

            return new GeometryModel3D(mesh, mat);
        }

        private Model3D CreateRightLeg(Material mat)
        {
            var mesh = new MeshGeometry3D();
            double hw = 2, hh = 6, hd = 2;

            // Front
            AddFace(mesh, new Point3D(-hw, -hh, hd), new Point3D(-hw, hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, -hh, hd), 4, 20, 8, 32);
            // Back
            AddFace(mesh, new Point3D(hw, -hh, -hd), new Point3D(hw, hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, -hh, -hd), 12, 20, 16, 32);
            // Right
            AddFace(mesh, new Point3D(hw, -hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, hh, -hd), new Point3D(hw, -hh, -hd), 0, 20, 4, 32);
            // Left
            AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, hh, hd), new Point3D(-hw, -hh, hd), 8, 20, 12, 32);
            // Top
            AddFace(mesh, new Point3D(-hw, hh, hd), new Point3D(-hw, hh, -hd), new Point3D(hw, hh, -hd), new Point3D(hw, hh, hd), 4, 16, 8, 20);
            // Bottom
            AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, -hh, hd), new Point3D(hw, -hh, hd), new Point3D(hw, -hh, -hd), 8, 16, 12, 20);

            return new GeometryModel3D(mesh, mat);
        }

        private Model3D CreateLeftLeg(Material mat, bool legacy)
        {
            var mesh = new MeshGeometry3D();
            double hw = 2, hh = 6, hd = 2;

            if (legacy)
            {
                // В скинах 64x32 текстуры левой ноги нет — используем правую.
                AddFace(mesh, new Point3D(-hw, -hh, hd), new Point3D(-hw, hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, -hh, hd), 4, 20, 8, 32);   // Front
                AddFace(mesh, new Point3D(hw, -hh, -hd), new Point3D(hw, hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, -hh, -hd), 12, 20, 16, 32); // Back
                AddFace(mesh, new Point3D(hw, -hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, hh, -hd), new Point3D(hw, -hh, -hd), 0, 20, 4, 32);       // Right
                AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, hh, hd), new Point3D(-hw, -hh, hd), 8, 20, 12, 32);  // Left
                AddFace(mesh, new Point3D(-hw, hh, hd), new Point3D(-hw, hh, -hd), new Point3D(hw, hh, -hd), new Point3D(hw, hh, hd), 4, 16, 8, 20);        // Top
                AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, -hh, hd), new Point3D(hw, -hh, hd), new Point3D(hw, -hh, -hd), 8, 16, 12, 20);   // Bottom
            }
            else
            {
                AddFace(mesh, new Point3D(-hw, -hh, hd), new Point3D(-hw, hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, -hh, hd), 20, 52, 24, 64);   // Front
                AddFace(mesh, new Point3D(hw, -hh, -hd), new Point3D(hw, hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, -hh, -hd), 28, 52, 32, 64); // Back
                AddFace(mesh, new Point3D(hw, -hh, hd), new Point3D(hw, hh, hd), new Point3D(hw, hh, -hd), new Point3D(hw, -hh, -hd), 16, 52, 20, 64);   // Right
                AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, hh, -hd), new Point3D(-hw, hh, hd), new Point3D(-hw, -hh, hd), 24, 52, 28, 64); // Left
                AddFace(mesh, new Point3D(-hw, hh, hd), new Point3D(-hw, hh, -hd), new Point3D(hw, hh, -hd), new Point3D(hw, hh, hd), 20, 48, 24, 52);    // Top
                AddFace(mesh, new Point3D(-hw, -hh, -hd), new Point3D(-hw, -hh, hd), new Point3D(hw, -hh, hd), new Point3D(hw, -hh, -hd), 24, 48, 28, 52); // Bottom
            }

            return new GeometryModel3D(mesh, mat);
        }
    }
}
