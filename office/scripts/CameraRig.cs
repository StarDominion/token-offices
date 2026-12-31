using System;
using Godot;

namespace AiOffice;

/// <summary>Three ways to look at the office: from above, up close at one screen or whiteboard, or on foot.</summary>
public partial class CameraRig : Node3D
{
    public enum View { Orbit, Desk, Walk }

    private const float EyeHeight = 1.62f, Nearest = 0.03f;
    /// <summary>How much of the window's height the screen takes at a desk, and how far it sits above
    /// the middle to leave room for the bar at the bottom.</summary>
    private const float Fill = 0.9f, Raise = 0.036f;

    /// <summary>How far the camera can move back from the office. The city keeps out of the way there.</summary>
    public const float MaxDistance = 50;

    public Plan Plan = null!;
    public City? City;
    public Camera3D Camera { get; } = new() { Near = Nearest, Far = 800 };
    public View Mode { get; private set; } = View.Orbit;
    /// <summary>True once the camera has mostly arrived where it was sent.</summary>
    public bool Arrived => _blend > 0.5f;

    private MeshInstance3D? _screen;
    private Vector2 _screenSize;
    private bool _seeThrough;
    private Vector3 _target;
    private float _yaw, _pitch = Mathf.DegToRad(44), _distance = 15, _wantDistance = 15;
    private readonly CharacterBody3D _walker = new() { CollisionLayer = 0, CollisionMask = 0, FloorSnapLength = 0.35f, FloorMaxAngle = Mathf.DegToRad(50) };
    private Vector2 _look;
    private Transform3D _from = Transform3D.Identity;
    private float _fromFov = 45, _blend = 1;

    private static float FovOf(View view) => view switch { View.Desk => 40, View.Walk => 70, _ => 45 };

    /// <summary>Where the mouse is, as told by input events, so that tests need not move the real one.</summary>
    public Vector2 Pointer { get; private set; }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouse mouse) Pointer = mouse.Position;
    }

    public override void _Ready()
    {
        AddChild(Camera);
        _walker.AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = 0.22f, Height = 1.7f }, Position = new(0, 0.87f, 0) });
        AddChild(_walker);
        ShowAll();
    }

    /// <summary>Looks at the middle of the office, from far enough away to see all of it.</summary>
    public void ShowAll()
    {
        var office = Plan.Extent;
        _target = new(office.GetCenter().X, 0, office.GetCenter().Y);
        _distance = _wantDistance = Mathf.Clamp(MathF.Max(office.Size.X, office.Size.Y * 1.4f), 15, MaxDistance);
    }

    private void Switch(View to)
    {
        (_from, _fromFov, _blend, Mode) = (Camera.GlobalTransform, Camera.Fov, 0, to);
        _walker.CollisionMask = to == View.Walk ? Furniture.SolidLayer | Plan.GroundLayer : 0;
        Input.MouseMode = to == View.Walk ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
    }

    public void Orbit()
    {
        if (Mode != View.Orbit) Switch(View.Orbit);
    }

    /// <summary>
    /// Goes up close to a screen, which may be on a desk or in someone's hands, or to a whiteboard. With
    /// <paramref name="seeThrough"/>, robots and walls that are in front of it are left out.
    /// </summary>
    public void GoToScreen(MeshInstance3D screen, Vector2 size, bool seeThrough = false)
    {
        (_screen, _screenSize, _seeThrough) = (screen, size, seeThrough);
        _target = screen.GlobalPosition with { Y = _target.Y };
        Plan.ViewLevel = Plan.LevelOf(screen.GlobalPosition.Y);
        Switch(View.Desk);
    }

    /// <summary>Starts walking on the pavement in front of the office, or at the place where the user was.</summary>
    public void Walk(Vector3? from, float yaw)
    {
        _walker.GlobalPosition = from ?? Plan.Arrival;
        _look = new(from == null ? Mathf.Pi : yaw, 0);
        _walker.Velocity = Vector3.Zero;
        Switch(View.Walk);
    }

    public bool Handle(InputEvent e)
    {
        if (Mode == View.Walk && e is InputEventMouseMotion look)
        {
            _look.X -= look.Relative.X * 0.0024f;
            _look.Y = Mathf.Clamp(_look.Y - look.Relative.Y * 0.0024f, -1.4f, 1.4f);
            return true;
        }
        if (Mode != View.Orbit) return false;
        switch (e)
        {
            case InputEventMouseMotion m when m.ButtonMask.HasFlag(MouseButtonMask.Right):
                _yaw -= m.Relative.X * 0.006f;
                _pitch = Mathf.Clamp(_pitch + m.Relative.Y * 0.005f, 0.15f, 1.5f);
                return true;
            case InputEventMouseMotion m when m.ButtonMask.HasFlag(MouseButtonMask.Middle):
                Pan(-m.Relative * _distance * 0.0011f);
                return true;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp }:
                _wantDistance = MathF.Max(2.5f, _wantDistance * 0.88f);
                return true;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown }:
                _wantDistance = MathF.Min(MaxDistance, _wantDistance * 1.13f);
                return true;
            default: return false;
        }
    }

    private void Pan(Vector2 by) =>
        _target = (_target + new Basis(Vector3.Up, _yaw) * new Vector3(by.X, 0, by.Y)).Clamp(new Vector3(0, -1, 0), new Vector3(Plan.Tiles, 100, Plan.Tiles));

    /// <summary>False while the user types in a text field.</summary>
    private bool KeysAreFree => GetViewport().GuiGetFocusOwner() == null && !Input.IsKeyPressed(Key.Ctrl);

    /// <summary>Where someone on foot looks: left and right, up and down.</summary>
    public Vector2 Look { get => _look; set => _look = value; }
    /// <summary>Walking direction for tests, which must not press real keys.</summary>
    public Vector2? TestMove;

    private Vector2 HeldDirection()
    {
        if (TestMove is { } move) return move;
        if (!KeysAreFree) return Vector2.Zero;
        static float Held(Key a, Key b) => Input.IsPhysicalKeyPressed(a) || Input.IsPhysicalKeyPressed(b) ? 1 : 0;
        return new Vector2(Held(Key.D, Key.Right) - Held(Key.A, Key.Left), Held(Key.S, Key.Down) - Held(Key.W, Key.Up)).LimitLength();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Mode != View.Walk) return;
        var move = HeldDirection();
        var speed = Input.IsKeyPressed(Key.Shift) ? 5f : 2.8f;
        var want = new Basis(Vector3.Up, _look.X) * new Vector3(move.X, 0, move.Y) * speed;
        var flat = (_walker.Velocity with { Y = 0 }).Lerp(want, MathF.Min(1, (float)delta * 12));
        var fall = _walker.IsOnFloor() ? 0 : _walker.Velocity.Y - 12 * (float)delta;
        _walker.Velocity = flat with { Y = fall };
        _walker.MoveAndSlide();
        // The lawn and the pavement have no edges, but the road is no place to walk.
        var at = _walker.GlobalPosition;
        if (at.Y < 0) _walker.Velocity = flat;
        _walker.GlobalPosition = new(Mathf.Clamp(at.X, -4.5f, Plan.Tiles + 4.5f), MathF.Max(0, at.Y), Mathf.Clamp(at.Z, -4.5f, Plan.Tiles + 4.5f));
    }

    public override void _Process(double delta)
    {
        var dt = (float)delta;
        if (Mode == View.Orbit)
        {
            Pan(HeldDirection() * _distance * 0.75f * dt);
            if (KeysAreFree) _yaw += ((Input.IsPhysicalKeyPressed(Key.Q) ? 1 : 0) - (Input.IsPhysicalKeyPressed(Key.E) ? 1 : 0)) * 1.8f * dt;
            _target.Y = Mathf.Lerp(_target.Y, Plan.ViewLevel * Plan.StoreyHeight, MathF.Min(1, dt * 8));
            _distance = Mathf.Lerp(_distance, _wantDistance, MathF.Min(1, dt * 10));
        }
        _blend = MathF.Min(1, _blend + dt / 0.55f);
        var t = Mathf.SmoothStep(0, 1, _blend);
        Camera.GlobalTransform = t < 1 ? _from.InterpolateWith(Goal(), t) : Goal();
        Camera.Fov = Mathf.Lerp(_fromFov, FovOf(Mode), t);
        // Nothing nearer than this is drawn. It moves up to just before the board on the last part of the way.
        Camera.Near = Mode == View.Desk && _seeThrough ? Mathf.Lerp(Nearest, MathF.Max(Nearest, ScreenDistance - 0.15f), Mathf.Clamp(t * 2 - 1, 0, 1)) : Nearest;
        var outside = Mode == View.Orbit || !Arrived;
        Plan.CutAway(outside ? Camera.GlobalPosition : null);
        City?.ClearView(outside ? Camera.GlobalTransform : null, _target);
    }

    /// <summary>How far from the screen the camera must be for all of it to fit in the window.</summary>
    private float ScreenDistance
    {
        get
        {
            var slope = MathF.Tan(Mathf.DegToRad(FovOf(View.Desk) / 2));
            return MathF.Max(_screenSize.Y / 2 / slope / Fill, _screenSize.X / 2 / slope / GetViewport().GetVisibleRect().Size.Aspect() / 0.97f);
        }
    }

    private Transform3D Goal()
    {
        switch (Mode)
        {
            case View.Desk when IsInstanceValid(_screen):
                return _screen!.GlobalTransform * new Transform3D(Basis.Identity, new(0, -_screenSize.Y * Raise, ScreenDistance));
            case View.Walk:
                return new(new Basis(Vector3.Up, _look.X) * new Basis(Vector3.Right, _look.Y), _walker.GlobalPosition + new Vector3(0, EyeHeight, 0));
            default:
                var basis = new Basis(Vector3.Up, _yaw) * new Basis(Vector3.Right, -_pitch);
                return new(basis, _target + new Vector3(0, 0.6f, 0) + basis.Z * _distance);
        }
    }

    // ---- picking ---------------------------------------------------------------------------------

    /// <summary>The thing under the mouse, or in the middle of the view when walking.</summary>
    public Node? Pick(uint mask)
    {
        var walking = Mode == View.Walk;
        var at = walking ? GetViewport().GetVisibleRect().Size / 2 : Pointer;
        var from = Camera.ProjectRayOrigin(at);
        // Floors are always in the way of what is below them.
        using var query = PhysicsRayQueryParameters3D.Create(from, from + Camera.ProjectRayNormal(at) * (walking ? 4 : 120), mask | Plan.GroundLayer);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
        return hit.Count > 0 ? (hit["collider"].AsGodotObject() as Node)?.GetParent() : null;
    }

    /// <summary>From the camera through the mouse.</summary>
    public (Vector3 From, Vector3 Direction) Ray => (Camera.ProjectRayOrigin(Pointer), Camera.ProjectRayNormal(Pointer));

    /// <summary>Where the mouse points on the floor of the storey in view, or on its level beside the office.</summary>
    public Vector3? FloorPoint()
    {
        var at = Pointer;
        return new Plane(Vector3.Up, Plan.ViewLevel * Plan.StoreyHeight).IntersectsRay(Camera.ProjectRayOrigin(at), Camera.ProjectRayNormal(at));
    }

    /// <summary>The console cell under the mouse on the screen in view, if any.</summary>
    public Vector2I? ConsoleCell(TerminalView view)
    {
        if (ScreenPoint(Pointer) is not { } uv) return null;
        return uv.X is < 0 or >= 1 || uv.Y is < 0 or >= 1 ? null : new((int)(uv.X * view.Cols), (int)(uv.Y * view.Rows));
    }

    /// <summary>
    /// Where a point of the window is on the screen or board in view: (0, 0) is its top left corner and (1, 1)
    /// its bottom right. Points beside it are outside that range.
    /// </summary>
    public Vector2? ScreenPoint(Vector2 at)
    {
        if (!IsInstanceValid(_screen)) return null;
        var toLocal = _screen!.GlobalTransform.AffineInverse();
        if (new Plane(Vector3.Back, 0).IntersectsRay(toLocal * Camera.ProjectRayOrigin(at), toLocal.Basis * Camera.ProjectRayNormal(at)) is not { } p) return null;
        return new(p.X / _screenSize.X + 0.5f, 0.5f - p.Y / _screenSize.Y);
    }
}
