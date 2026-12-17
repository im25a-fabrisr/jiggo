using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

internal enum JiggoPart : byte
{
    Body,
    Arm,
    Jacket,
    Metal,
    Legs,
    HangingLoop,
    Prop
}

internal sealed class JiggoRig
{
    public const double CameraWidth = 1.37;
    public const double CameraTilt = 0.02;

    private const double DropWhileHeld = 0.086;
    private static readonly double CameraUpLength = Math.Sqrt(1 + CameraTilt * CameraTilt);
    private static readonly Point3D RearGrip = new Point3D(0, 0.807, -0.247);
    private readonly Model3DGroup posingArm = new Model3DGroup();
    private readonly Model3DGroup prop = new Model3DGroup();
    private readonly List<DeformedPart> suspendedParts = new List<DeformedPart>();
    private readonly List<MeshGeometry3D> legMeshes = new List<MeshGeometry3D>();
    private readonly AxisAngleRotation3D armLift = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D armTurn = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
    private readonly AxisAngleRotation3D face = new AxisAngleRotation3D(new Vector3D(0, 1, 0), -13);
    private readonly RotateTransform3D viewRotation;
    private readonly TranslateTransform3D bodyDrop = new TranslateTransform3D();
    private readonly ScaleTransform3D catchStretch;
    private readonly AxisAngleRotation3D propTilt = new AxisAngleRotation3D(new Vector3D(0, 0, 1), 0);
    private readonly TranslateTransform3D propOffset = new TranslateTransform3D();
    private double facing = -13;
    private double reach;
    private double pull;
    private double sway;

    public Model3DGroup Model { get; private set; }

    public JiggoRig()
    {
        var shoulder = new Point3D(0.304, 0.499, 0.020);
        catchStretch = new ScaleTransform3D(1, 1, 1, shoulder.X, shoulder.Y, shoulder.Z);
        var armPose = new Transform3DGroup();
        armPose.Children.Add(catchStretch);
        armPose.Children.Add(new RotateTransform3D(armLift, shoulder));
        armPose.Children.Add(new RotateTransform3D(armTurn, shoulder));
        posingArm.Transform = armPose;
        var propPose = new Transform3DGroup();
        propPose.Children.Add(new RotateTransform3D(propTilt, new Point3D(0.424, -0.15, 0.16)));
        propPose.Children.Add(propOffset);
        prop.Transform = propPose;
        posingArm.Children.Add(prop);

        viewRotation = new RotateTransform3D(face);
        var bodyPose = new Transform3DGroup();
        bodyPose.Children.Add(viewRotation);
        bodyPose.Children.Add(bodyDrop);
        Model = new Model3DGroup { Transform = bodyPose };
        Model.Children.Add(posingArm);
    }

    public void AddPart(JiggoPart part, GeometryModel3D piece)
    {
        Func<Point3D, Vector3D> offset = null;
        switch (part)
        {
            case JiggoPart.Jacket:
                offset = JacketOffset;
                break;
            case JiggoPart.Legs:
                offset = LegOffset;
                break;
            case JiggoPart.HangingLoop:
                offset = LoopOffset;
                break;
        }
        if (offset != null)
        {
            var mesh = (MeshGeometry3D)piece.Geometry;
            suspendedParts.Add(new DeformedPart(mesh, offset,
                part == JiggoPart.Legs ? (Func<Point3D, Vector3D>)LegSwingOffset : null));
            if (part == JiggoPart.Legs && mesh.Positions.Count > 0)
                legMeshes.Add(mesh);
            Model.Children.Add(piece);
        }
        else
        {
            piece.Freeze();
            if (part == JiggoPart.Metal || part == JiggoPart.Prop)
                prop.Children.Add(piece);
            else
                (part == JiggoPart.Arm ? posingArm : Model).Children.Add(piece);
        }
    }

    public void Turn(double degrees)
    {
        Face(facing + degrees);
    }

    public void Face(double angle)
    {
        facing = WrapAngle(angle);
        UpdateFacing();
    }

    public void Pose(double reachAmount, double pullAmount, double legSwing, double gap, double catchAmount)
    {
        bool directionChanged = reach != reachAmount || pull != pullAmount;
        if (reach != reachAmount)
        {
            reach = reachAmount;
            armLift.Angle = -78 * reach;
            armTurn.Angle = -10 * reach;
        }
        if (pull != pullAmount)
        {
            pull = pullAmount;
            bodyDrop.OffsetY = -DropWhileHeld * pull;
        }
        if (directionChanged || sway != legSwing)
        {
            sway = legSwing;
            foreach (var part in suspendedParts)
                part.Apply(pull, sway);
        }
        catchStretch.ScaleY = 1 + 0.177 * catchAmount;
        propTilt.Angle = 25 * gap;
        propOffset.OffsetX = 0.043 * gap;
        propOffset.OffsetY = -0.176 * gap;
        propOffset.OffsetZ = 0.026 * gap;
        if (directionChanged)
            UpdateFacing();
    }

    private void UpdateFacing()
    {
        double duringReach = facing + WrapAngle(-6 - facing) * reach;
        face.Angle = duringReach + WrapAngle(-duringReach) * pull;
    }

    public Point GripPoint(Size viewport)
    {
        var projected = viewRotation.Transform(RearGrip + LoopOffset(RearGrip));
        projected.Y -= DropWhileHeld;
        return Project(projected, viewport);
    }

    public double TaskbarOffset(Size viewport, Matrix tilt)
    {
        if (legMeshes.Count == 0)
            return 0;

        // Ground the lowest sole after the 3D pose and the overlay's tilt.
        Matrix3D pose = Model.Transform.Value;
        double lowest = double.NegativeInfinity;
        foreach (var mesh in legMeshes)
            foreach (var vertex in mesh.Positions)
                lowest = Math.Max(lowest, tilt.Transform(Project(pose.Transform(vertex), viewport)).Y);
        return viewport.Height - lowest;
    }

    private static Point Project(Point3D point, Size viewport)
    {
        double pixelsPerUnit = viewport.Width / CameraWidth;
        return new Point(viewport.Width / 2 + point.X * pixelsPerUnit,
            viewport.Height / 2 - (point.Y - point.Z * CameraTilt) * pixelsPerUnit / CameraUpLength);
    }

    private static double WrapAngle(double angle)
    {
        return ((angle + 180) % 360 + 360) % 360 - 180;
    }

    private static Vector3D JacketOffset(Point3D vertex)
    {
        double x = vertex.X / 0.246;
        double y = (vertex.Y - 0.754) / 0.225;
        double z = (vertex.Z + 0.249) / 0.116;
        double strength = Math.Max(0, (Math.Exp(-(x * x + y * y + z * z)) - 0.038) / 0.962);
        return new Vector3D(-vertex.X * 0.27, 0.221, -0.036) * strength;
    }

    private static Vector3D LoopOffset(Point3D vertex)
    {
        double exposed = Ease01((vertex.Y - 0.734) / (RearGrip.Y - 0.734));
        return JacketOffset(vertex) + new Vector3D(-vertex.X * 0.28, 0.103, -0.015) * exposed;
    }

    private static Vector3D LegOffset(Point3D vertex)
    {
        double weight = Ease01((-vertex.Y - 0.21) / 0.76);
        double toes = Ease01((vertex.Z - 0.07) / 0.15);
        return new Vector3D(-vertex.X * 0.27, -0.016 - 0.029 * toes, -0.048) * weight;
    }

    private static Vector3D LegSwingOffset(Point3D vertex)
    {
        double weight = Ease01((-vertex.Y - 0.32) / 0.67);
        double side = vertex.X < 0 ? -1 : 1;
        return new Vector3D(0.026, -0.018 * side, 0.087 * side) * weight;
    }

    private static double Ease01(double value)
    {
        double t = Math.Max(0, Math.Min(1, value));
        return t * t * (3 - 2 * t);
    }

    private sealed class DeformedPart
    {
        private readonly MeshGeometry3D mesh;
        private readonly Point3DCollection rest;
        private readonly Vector3D[] offsets;
        private readonly Vector3D[] swings;
        private readonly Point3D[] points;
        private readonly bool moves;
        private double lastAmount, lastSwing;

        public DeformedPart(MeshGeometry3D mesh, Func<Point3D, Vector3D> offset, Func<Point3D, Vector3D> swing)
        {
            this.mesh = mesh;
            rest = mesh.Positions;
            rest.Freeze();
            offsets = new Vector3D[rest.Count];
            swings = swing == null ? null : new Vector3D[rest.Count];
            points = new Point3D[rest.Count];
            for (int i = 0; i < rest.Count; i++)
            {
                offsets[i] = offset(rest[i]);
                if (swings != null)
                    swings[i] = swing(rest[i]);
                moves |= offsets[i].LengthSquared > 0;
            }
        }

        public void Apply(double amount, double swing)
        {
            if (swings == null)
                swing = 0;
            if (!moves || (amount == lastAmount && swing == lastSwing))
                return;
            lastAmount = amount;
            lastSwing = swing;
            if (amount == 0 && swing == 0)
            {
                mesh.Positions = rest;
                return;
            }
            for (int i = 0; i < rest.Count; i++)
                points[i] = rest[i] + offsets[i] * amount + (swings == null ? new Vector3D() : swings[i] * swing);

            var positions = new Point3DCollection(points);
            positions.Freeze();
            mesh.Positions = positions;
        }
    }
}
