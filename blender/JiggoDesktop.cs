using System;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: System.Reflection.AssemblyFileVersion("0.6.3.0")]

internal static class JiggoDesktop
{
    private const double AspectHeight = 1.708333333;

    private static JiggoRig LoadModel(string path)
    {
        var rig = new JiggoRig();
        using (var file = File.OpenRead(path))
        using (var archive = new GZipStream(file, CompressionMode.Decompress))
        using (var reader = new BinaryReader(archive))
        {
            if (Encoding.ASCII.GetString(reader.ReadBytes(8)) != "JIGGO3D\x04")
                throw new InvalidDataException("Die 3D-Datei hat ein unbekanntes Format.");

            var materialCount = reader.ReadInt32();
            for (var part = 0; part < materialCount; part++)
            {
                var group = (JiggoPart)reader.ReadByte();
                if (group > JiggoPart.Prop)
                    throw new InvalidDataException("Die 3D-Datei enthält eine unbekannte Figurengruppe.");
                var color = Color.FromRgb(reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
                var imageLength = reader.ReadInt32();
                Brush brush = new SolidColorBrush(color);

                if (imageLength > 0)
                {
                    using (var imageData = new MemoryStream(reader.ReadBytes(imageLength), false))
                    {
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.StreamSource = imageData;
                        bitmap.EndInit();
                        bitmap.Freeze();
                        brush = new ImageBrush(bitmap) { Stretch = Stretch.Fill };
                    }
                }

                var vertexCount = reader.ReadInt32();
                var indexCount = reader.ReadInt32();
                var mesh = new MeshGeometry3D
                {
                    Positions = new Point3DCollection(vertexCount),
                    Normals = new Vector3DCollection(vertexCount),
                    TextureCoordinates = new PointCollection(vertexCount),
                    TriangleIndices = new Int32Collection(indexCount)
                };
                for (var i = 0; i < vertexCount; i++)
                {
                    mesh.Positions.Add(new Point3D(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()));
                    mesh.Normals.Add(new Vector3D(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()));
                    mesh.TextureCoordinates.Add(new Point(reader.ReadSingle(), reader.ReadSingle()));
                }
                for (var i = 0; i < indexCount; i++)
                    mesh.TriangleIndices.Add(reader.ReadInt32());

                Material finish = new DiffuseMaterial(brush);
                if (group == JiggoPart.Metal)
                {
                    var metal = new MaterialGroup();
                    metal.Children.Add(finish);
                    metal.Children.Add(new SpecularMaterial(
                        new SolidColorBrush(Color.FromArgb(110, 184, 188, 196)), 29));
                    finish = metal;
                }
                rig.AddPart(group, new GeometryModel3D(mesh, finish));
            }
        }
        return rig;
    }

    private static Viewport3D CreateView(JiggoRig rig)
    {
        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Color.FromRgb(190, 190, 195)));
        scene.Children.Add(new DirectionalLight(Color.FromRgb(90, 88, 86), new Vector3D(0.35, -0.45, -1)));
        scene.Children.Add(new DirectionalLight(Color.FromRgb(57, 59, 64), new Vector3D(-0.6, -0.35, 1)));
        scene.Children.Add(rig.Model);
        var view = new Viewport3D
        {
            Camera = new OrthographicCamera(new Point3D(0, 5 * JiggoRig.CameraTilt, 5),
                                            new Vector3D(0, -JiggoRig.CameraTilt, -1),
                                            new Vector3D(0, 1, 0), JiggoRig.CameraWidth)
            {
                NearPlaneDistance = 1,
                FarPlaneDistance = 10
            }
        };
        view.Children.Add(new ModelVisual3D { Content = scene });
        return view;
    }

    private static Grid CreateFigure(Viewport3D view, JiggoMotion motion)
    {
        var figure = new Grid
        {
            CacheMode = new BitmapCache(),
            RenderTransformOrigin = JiggoMotion.TransformOrigin,
            RenderTransform = motion.Transform
        };
        figure.Children.Add(view);
        return figure;
    }

    private static void SavePreview(Viewport3D view, string output)
    {
        const int width = 225;
        const int height = 384;
        var grid = new Grid { Background = new SolidColorBrush(Color.FromRgb(162, 167, 177)) };
        grid.Children.Add(view);
        grid.Measure(new Size(width, height));
        grid.Arrange(new Rect(0, 0, width, height));
        grid.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(grid);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(output))
            png.Save(file);
    }

    private static void ShowOverlay(Viewport3D view, JiggoRig rig, JiggoMotion motion)
    {
        var figure = CreateFigure(view, motion);
        var window = new Window
        {
            Title = "Jiggo Beta 6",
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ResizeMode = ResizeMode.NoResize,
            Width = 143,
            Height = 143 * AspectHeight,
            Content = figure,
            ShowInTaskbar = false,
            ShowActivated = false
        };
        var area = SystemParameters.WorkArea;
        Action<double> moveHorizontally = left =>
            window.Left = Math.Max(area.Left, Math.Min(left, area.Right - window.Width));
        Action<double> dockToTaskbar = left =>
        {
            window.Top = area.Bottom - window.Height;
            moveHorizontally(left);
        };
        dockToTaskbar(area.Right - window.Width - 18);

        Action groundFeet = () => motion.StandOnTaskbar(rig, figure.RenderSize);
        figure.SizeChanged += (sender, e) => groundFeet();
        motion.FrameUpdated += () =>
        {
            rig.Pose(motion.Reach, motion.Pull, motion.LegSwing, motion.PropGap, motion.CatchReach);
            groundFeet();
        };
        JiggoChatWindow chat = null;
        Action openChat = () =>
        {
            if (chat == null)
                chat = new JiggoChatWindow(window);
            chat.Open();
        };
        var pointer = new JiggoPointer(window, motion, rig, moveHorizontally, openChat);
        window.MouseWheel += (sender, e) =>
        {
            if (pointer.IsDragging)
                return;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                var width = Math.Min(420, Math.Max(84, window.Width + e.Delta * 0.15));
                double left = window.Left + (window.Width - width) / 2;
                window.Width = width;
                window.Height = width * AspectHeight;
                dockToTaskbar(left);
            }
            else
            {
                rig.Turn(e.Delta / 8.0);
                groundFeet();
            }
        };
        var menu = new ContextMenu();
        var chatItem = new MenuItem { Header = "Chat öffnen" };
        chatItem.Click += (sender, e) => openChat();
        menu.Items.Add(chatItem);
        var front = new MenuItem { Header = "Von vorne" };
        front.Click += (sender, e) =>
        {
            rig.Face(0);
            groundFeet();
        };
        menu.Items.Add(front);
        var quit = new MenuItem { Header = "Jiggo beenden" };
        quit.Click += (sender, e) => window.Close();
        menu.Items.Add(quit);
        window.ContextMenu = menu;
        window.KeyDown += (sender, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (chat != null && chat.IsVisible)
                    chat.Dismiss();
                else
                    window.Close();
            }
        };
        PropertyChangedEventHandler onWorkAreaChanged = (sender, e) =>
        {
            if (e.PropertyName != "WorkArea")
                return;
            area = SystemParameters.WorkArea;
            dockToTaskbar(window.Left);
        };
        SystemParameters.StaticPropertyChanged += onWorkAreaChanged;
        try { window.ShowDialog(); }
        finally { SystemParameters.StaticPropertyChanged -= onWorkAreaChanged; }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "blender", "jiggo-companion.model");
            var rig = LoadModel(path);
            using (var motion = new JiggoMotion())
            {
                var view = CreateView(rig);
                if (args.Length == 2 && args[0] == "--preview")
                    SavePreview(view, args[1]);
                else
                {
                    bool first;
                    using (var singleInstance = new Mutex(true, @"Local\Jiggo.Beta6", out first))
                    {
                        if (!first)
                            return 0;
                        try { ShowOverlay(view, rig, motion); }
                        finally { singleInstance.ReleaseMutex(); }
                    }
                }
            }
            return 0;
        }
        catch (Exception error)
        {
            if (args.Length == 2 && args[0] == "--preview")
                File.WriteAllText(args[1] + ".error.txt", error.ToString());
            else
                MessageBox.Show(error.Message, "Jiggo Beta 6", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}
