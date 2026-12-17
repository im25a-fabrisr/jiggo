using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

internal sealed class JiggoMotion : IDisposable
{
    public static readonly Point TransformOrigin = new Point(0.5, 0.53);

    private readonly ScaleTransform pitch = new ScaleTransform();
    private readonly RotateTransform roll = new RotateTransform();
    private readonly TranslateTransform floorOffset = new TranslateTransform();
    private readonly Spring pitchSpring = new Spring();
    private readonly Spring rollSpring = new Spring();
    private readonly Spring reachSpring = new Spring();
    private readonly Spring pullSpring = new Spring();
    private readonly Spring legSpring = new Spring();
    private readonly Stopwatch clock = new Stopwatch();
    private Vector hoverTilt;
    private double dragTilt;
    private bool hovering;
    private bool dragging;
    private bool rendering;
    private double lastFrame;
    private double reachTime;
    private double swingPhase;
    private double catchTime = -1;
    private bool queuedReach;

    public TransformGroup Transform { get; private set; }
    public double Reach { get { return Math.Max(0, Math.Min(1, reachSpring.Position)); } }
    public double Pull { get { return Math.Max(0, Math.Min(1, pullSpring.Position)); } }
    public double LegSwing { get { return Clamp(legSpring.Position, 1) * Pull; } }
    public double PropGap
    {
        get
        {
            if (catchTime < 0 || catchTime >= 0.36)
                return 0;
            if (catchTime < 0.22)
                return Math.Pow(catchTime / 0.22, 2);
            return 1 - Smooth((catchTime - 0.22) / 0.14);
        }
    }
    public double CatchReach
    {
        get
        {
            if (catchTime < 0)
                return 0;
            return Smooth((catchTime - 0.09) / 0.26)
                * (1 - Smooth((catchTime - 0.37) / 0.28));
        }
    }
    public event Action FrameUpdated;

    public JiggoMotion()
    {
        Transform = new TransformGroup();
        Transform.Children.Add(pitch);
        Transform.Children.Add(roll);
        Transform.Children.Add(floorOffset);
    }

    public void StandOnTaskbar(JiggoRig rig, Size viewport)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0)
            return;
        Matrix tilt = pitch.Value;
        tilt.Append(roll.Value);
        floorOffset.Y = rig.TaskbarOffset(viewport, AroundFigureOrigin(tilt, viewport));
    }

    public Point TransformPoint(Point point, Size viewport)
    {
        return AroundFigureOrigin(Transform.Value, viewport).Transform(point);
    }

    private static Matrix AroundFigureOrigin(Matrix transform, Size viewport)
    {
        double x = viewport.Width * TransformOrigin.X;
        double y = viewport.Height * TransformOrigin.Y;
        transform.TranslatePrepend(-x, -y);
        transform.Translate(x, y);
        return transform;
    }

    public void Hover(Point point, Size viewport)
    {
        double horizontal = Clamp((point.X / Math.Max(1, viewport.Width) - 0.5) * 2, 1);
        double vertical = Clamp((point.Y / Math.Max(1, viewport.Height) - 0.5) * 2, 1);
        hoverTilt = new Vector(horizontal * 2.25, vertical * 1.45);
        if (!hovering)
        {
            rollSpring.Velocity += 23 * horizontal;
            pitchSpring.Velocity += 20;
        }
        hovering = true;
        StartRendering();
    }

    public void Leave()
    {
        hovering = false;
        hoverTilt = new Vector();
        StartRendering();
    }

    public void Tap()
    {
        if (catchTime >= 0)
            queuedReach = true;
        else
            reachTime = 0.80;
        pitchSpring.Velocity = Math.Min(35, pitchSpring.Velocity + 24);
        StartRendering();
    }

    public void Drag(double pixelsPerSecond)
    {
        if (!dragging)
        {
            swingPhase = 0;
            catchTime = -1;
            queuedReach = false;
        }
        dragging = true;
        reachTime = 0;
        dragTilt = Clamp(pixelsPerSecond * 0.009, 8);
        StartRendering();
    }

    public void Release()
    {
        if (dragging)
            catchTime = 0;
        dragging = false;
        dragTilt = 0;
        StartRendering();
    }

    private void StartRendering()
    {
        if (rendering)
            return;
        rendering = true;
        lastFrame = 0;
        clock.Restart();
        CompositionTarget.Rendering += Render;
    }

    private void Render(object sender, EventArgs e)
    {
        double now = clock.Elapsed.TotalSeconds;
        double elapsed = now - lastFrame;
        lastFrame = now;
        if (Advance(elapsed))
            Dispose();
    }

    internal bool Advance(double elapsed)
    {
        double remaining = Math.Min(0.08, Math.Max(0, elapsed));
        while (remaining > 0)
        {
            double step = Math.Min(remaining, 0.008);
            rollSpring.Advance(dragging ? dragTilt : hoverTilt.X, step, 0.014);
            pitchSpring.Advance(dragging ? 0 : hoverTilt.Y, step, 0.014);
            reachSpring.Advance(reachTime > 0 ? 1 : 0, step, 0.001);
            pullSpring.Advance(dragging ? 1 : 0, step, 0.001);
            swingPhase = (swingPhase + 6.1 * step) % (2 * Math.PI);
            var legTarget = dragging ? 0.67 * Math.Sin(swingPhase) + 0.055 * dragTilt : 0;
            legSpring.Advance(legTarget, step, 0.002);
            reachTime = Math.Max(0, reachTime - step);
            if (catchTime >= 0)
            {
                catchTime += step;
                if (catchTime >= 0.66)
                {
                    catchTime = -1;
                    if (queuedReach)
                    {
                        queuedReach = false;
                        reachTime = 0.80;
                    }
                }
            }
            dragTilt *= Math.Exp(-6.8 * step);
            remaining -= step;
        }
        UpdateTransform();
        var handlers = FrameUpdated;
        if (handlers != null)
            handlers();

        return !dragging && catchTime < 0
            && rollSpring.IsAtRest(hoverTilt.X, 0.014)
            && pitchSpring.IsAtRest(hoverTilt.Y, 0.014)
            && Math.Abs(dragTilt) < 0.01
            && reachTime == 0 && reachSpring.IsAtRest(0, 0.001)
            && pullSpring.IsAtRest(0, 0.001) && legSpring.IsAtRest(0, 0.002);
    }

    private void UpdateTransform()
    {
        // Animate the cached figure when the camera angle has not changed.
        roll.Angle = -rollSpring.Position;
        pitch.ScaleY = 1 - 0.0065 * Math.Abs(pitchSpring.Position) + 0.007 * Pull;
    }

    public void Dispose()
    {
        CompositionTarget.Rendering -= Render;
        rendering = false;
        clock.Stop();
    }

    private static double Clamp(double value, double maximum)
    {
        return Math.Max(-maximum, Math.Min(maximum, value));
    }

    private static double Smooth(double value)
    {
        double t = Math.Max(0, Math.Min(1, value));
        return t * t * (3 - 2 * t);
    }

    private sealed class Spring
    {
        public double Position;
        public double Velocity;

        public bool IsAtRest(double target, double tolerance)
        {
            return Math.Abs(Position - target) <= tolerance && Math.Abs(Velocity) <= tolerance * 8;
        }

        public void Advance(double target, double elapsed, double tolerance)
        {
            Velocity += (235 * (target - Position) - 19 * Velocity) * elapsed;
            Position += Velocity * elapsed;
            if (IsAtRest(target, tolerance))
            {
                Position = target;
                Velocity = 0;
            }
        }
    }
}

internal sealed class JiggoPointer
{
    private const double DragThreshold = 3.5;
    private readonly Window window;
    private readonly JiggoMotion motion;
    private readonly JiggoRig rig;
    private readonly Action<double> moveHorizontally;
    private readonly Action onClick;
    private readonly Stopwatch dragClock = new Stopwatch();
    private Point pressScreen;
    private Point pressLocal;
    private double windowOriginX;
    private double lastOffsetX;
    private double lastMove;
    private bool dragging;
    private bool pressed;
    private bool movedSincePress;

    public bool IsDragging { get { return dragging; } }

    public JiggoPointer(Window window, JiggoMotion motion, JiggoRig rig, Action<double> moveHorizontally, Action onClick)
    {
        this.window = window;
        this.motion = motion;
        this.rig = rig;
        this.moveHorizontally = moveHorizontally;
        this.onClick = onClick;
        window.MouseEnter += (sender, e) => UpdateHover(e);
        window.MouseLeave += (sender, e) => motion.Leave();
        window.MouseLeftButtonDown += Press;
        window.MouseMove += Move;
        window.MouseLeftButtonUp += Release;
        window.LostMouseCapture += (sender, e) => Finish();
        motion.FrameUpdated += UpdateDragAnchor;
    }

    private void UpdateHover(MouseEventArgs e)
    {
        if (!pressed)
            motion.Hover(e.GetPosition(window), window.RenderSize);
    }

    private void Press(object sender, MouseButtonEventArgs e)
    {
        if (!window.CaptureMouse())
            return;

        pressLocal = e.GetPosition(window);
        pressScreen = window.PointToScreen(pressLocal);
        windowOriginX = window.Left;
        lastOffsetX = 0;
        lastMove = 0;
        dragging = false;
        pressed = true;
        movedSincePress = false;
        dragClock.Restart();
        e.Handled = true;
    }

    private void Move(object sender, MouseEventArgs e)
    {
        if (!pressed)
        {
            UpdateHover(e);
            return;
        }
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            Finish();
            return;
        }

        Vector deviceOffset = window.PointToScreen(e.GetPosition(window)) - pressScreen;
        var source = PresentationSource.FromVisual(window);
        if (source == null)
            return;
        Vector offset = source.CompositionTarget.TransformFromDevice.Transform(deviceOffset);
        movedSincePress |= offset.LengthSquared >= DragThreshold * DragThreshold;
        if (!dragging && Math.Abs(offset.X) < DragThreshold)
            return;

        double step = offset.X - lastOffsetX;
        if (Math.Abs(step) < 0.22)
            return;

        dragging = true;
        double now = dragClock.Elapsed.TotalSeconds;
        motion.Drag(step / Math.Max(0.016, now - lastMove));
        lastOffsetX = offset.X;
        lastMove = now;
        UpdateDragAnchor();
        e.Handled = true;
    }

    private void UpdateDragAnchor()
    {
        if (!dragging)
            return;
        var viewport = window.RenderSize;
        var grip = motion.TransformPoint(rig.GripPoint(viewport), viewport);
        double anchorOffset = (pressLocal.X - grip.X) * motion.Pull;
        moveHorizontally(windowOriginX + lastOffsetX + anchorOffset);
    }

    private void Release(object sender, MouseButtonEventArgs e)
    {
        bool tap = pressed && !movedSincePress;
        Finish();
        if (tap)
        {
            motion.Tap();
            onClick();
        }
        if (window.IsMouseOver)
            UpdateHover(e);
        e.Handled = true;
    }

    private void Finish()
    {
        if (!pressed)
            return;
        pressed = false;
        dragging = false;
        dragClock.Stop();
        if (window.IsMouseCaptured)
            window.ReleaseMouseCapture();
        motion.Release();
        if (!window.IsMouseOver)
            motion.Leave();
    }
}
