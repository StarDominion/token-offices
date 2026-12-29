using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

namespace AiOffice;

/// <summary>Hanging up paintings and giving them pictures. The pictures come from a small server in run.mjs.</summary>
public partial class Paintings : OfficeTest
{
    private readonly string _site = System.Environment.GetEnvironmentVariable("TEST_PICTURES")!;

    protected override async Task Run()
    {
        var (plan, builder, hud) = (_office.Plan, _office.Builder, _office.Hud);
        static Vector2 Shape(Furniture f) => ((QuadMesh)f.Canvas!.Mesh).Size;
        static bool IsWide(Furniture f) => MathF.Abs(Shape(f).Aspect() - 2) < 0.01f;
        LineEdit Address() => hud.FindChildren("*", "LineEdit", true, false).Cast<LineEdit>().Single(l => l.IsVisibleInTree());
        async Task Enter(string url)
        {
            Address().Text = url;
            Press(Key.Enter);
            await Pause(0.05);
        }
        bool Says(string text) => hud.FindChildren("*", "Label", true, false).Cast<Label>().Any(l => l.IsVisibleInTree() && l.Text.Contains(text));

        var old = plan.Items.Values.Single(f => f.Kind.IsHanging);
        await Until("a saved painting shows its picture, though the site is gone", () => IsWide(old));
        await Until("there is money", () => plan.Balance != null, 20);
        await ZoomOut(3);

        // ---- hanging it up ----
        Press(Key.B, 'b');
        var before = plan.Balance!.Value;
        builder.Take("painting");
        await PointAt(new(9, 0, 6));
        Check(!builder.Drop(false), "a painting needs a wall");
        await PointAt(new(13.5f, 1.5f, 0.06f));
        Check(!builder.Drop(false), "and not a window");
        await PointAt(new(12.5f, 1.5f, 0.06f));
        Check(builder.Held is { Turns: 2 } held && held.Cell == new Vector2I(24, 0), "pointing at a wall puts it there");
        Check(builder.Drop(false) && plan.Balance == before - Catalog.Items["painting"].Price, "it can hang over a water cooler");
        var painting = plan.Items.Values.Single(f => f.Kind.IsHanging && f != old);
        var wall = new Edge(0, 12, 0, true);
        Check(plan.Wall([wall], null).Problem != null && plan.Wall([wall], WallKind.Window).Problem != null, "its wall has to stay");
        Check(!plan.Fits("painting", new(24, 0), 2) && plan.Fits("plant", new(24, 0), 0), "nothing else hangs there, but the floor is free");

        // ---- its picture ----
        Check(hud.AsksForPicture, "a new painting asks for a picture");
        await Enter("picture.png");
        await Until("nonsense is refused", () => Says("not a web address"));
        await Enter(_site + "/missing.png");
        await Until("a missing image is explained", () => Says("404"));
        await Enter(_site + "/page");
        await Until("so is a web page", () => Says("web page"));
        await Enter(_site + "/text.png");
        await Until("and a file that is no image", () => Says("cannot be shown"));
        Check(hud.AsksForPicture && painting.Picture == "" && !IsWide(painting), "nothing has changed so far");
        await Enter($"  {_site}/wide.png ");
        await Until("an image is hung up", () => !hud.DialogOpen && IsWide(painting));
        PlacedItem Saved() => JsonSerializer.Deserialize<Layout>(File.ReadAllText(Plan.LayoutFile), Bridge.Json)!.Items.Single(i => i.Id == painting.Id);
        Check(Saved().Picture == _site + "/wide.png", "its address is saved");
        Check(Directory.GetFiles(Path.Combine(Bridge.Home, "pictures")).Length == 2, "and so is the image");

        builder.Undo();
        Check(painting.Picture == "" && !IsWide(painting), "undo takes the picture out");
        _office.SetMode(Mode.View);

        // ---- changing it later ----
        await Pause(0.8);
        var at = _office.Rig.Camera.UnprojectPosition(painting.Canvas!.GlobalPosition);
        await PointAt(painting.Canvas.GlobalPosition);
        foreach (var pressed in new[] { true, false })
            GetTree().Root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at });
        await Pause(0.1);
        Check(hud.AsksForPicture, "clicking a painting asks for another picture");
        await Enter(_site + "/slow.png");
        Press(Key.Escape);
        await Pause(1.2);
        Check(!hud.DialogOpen && painting.Picture == "", "Escape stops a download");

        // ---- kinds of images ----
        async Task<Image> Load(string name, byte[] data)
        {
            var url = "http://127.0.0.1:1/" + name;
            var file = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url)));
            File.WriteAllBytes(Path.Combine(Bridge.Home, "pictures", file), data);
            return ((ImageTexture)await Pictures.Get(url)).GetImage();
        }
        var big = Image.CreateEmpty(3000, 1500, false, Image.Format.Rgb8);
        big.Fill(Colors.Red);
        var clear = Image.CreateEmpty(30, 60, false, Image.Format.Rgba8);
        clear.FillRect(new(0, 0, 30, 30), Colors.Red);
        Check((await Load("big.jpg", big.SaveJpgToBuffer())).GetSize() == new Vector2I(1024, 512), "a big JPEG is made smaller");
        var flat = await Load("clear.webp", clear.SaveWebpToBuffer());
        Check(flat.GetPixel(15, 10).G < 0.1f && flat.GetPixel(15, 50) is { R: > 0.95f, G: > 0.95f, A: 1 }, "a see-through WebP gets white paper behind it");
        byte[] bmp = [0x42, 0x4d, 58, 0, 0, 0, 0, 0, 0, 0, 54, 0, 0, 0, 40, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 24, 0, 0, 0, 0, 0, 4, 0, 0, 0, .. new byte[16], 0, 0, 255, 0];
        Check((await Load("dot.bmp", bmp)).GetSize() == Vector2I.One, "a BMP works too");

        // ---- walls that are cut down ----
        Check(plan.Fits("painting", new(6, 25), 0), "the wall in front of the camera takes paintings too");
        var near = plan.Add("painting", new(6, 25), 0);
        await Pause(0.1);
        Check(!near.Visible && painting.Visible, "but one there is left out of the view with its wall");
        _office.SetMode(Mode.Build);
        await Pause(0.1);
        Check(near.Visible, "except while building");
        await PointAt(new(9.5f, 0, 12.4f));
        builder.Take("painting");
        await Pause(0.1);
        Check(builder.Held is { Turns: 0 } low && low.Cell == new Vector2I(18, 25), "and pointing at the floor finds the wall that is cut down");
        builder.Cancel();

        // ---- other sizes ----
        foreach (var (type, kind) in Catalog.Items.Where(i => i.Value.Picture != default))
        {
            var any = Furniture.Create(type);
            any.ShowPicture(ImageTexture.CreateFromImage(big));
            var (room, shape) = (kind.Picture, Shape(any));
            Check(any.IsPainting && shape.X <= room.X + 0.001f && shape.Y <= room.Y + 0.001f && MathF.Abs(shape.Aspect() - 2) < 0.01f && room.X + 0.08f < kind.Size.X * Plan.CellSize, $"a picture keeps its shape in the {kind.Name.ToLower()}");
            any.Free();
        }
        Check(!plan.Fits("painting_wide", new(18, 0), 2), "a wide painting cannot hang half over a window");
        plan.Wall([new(0, 10, 0, true), new(0, 11, 0, true), new(0, 9, 0, true)], WallKind.Wall).Do!();
        plan.BuildShell();
        builder.Take("painting_large");
        await PointAt(new(10.5f, 1.5f, 0.06f));
        Check(builder.Held!.Cell == new Vector2I(18, 0), "a large painting is centred on the mouse");
        await PointAt(new(9.5f, 1.5f, 0.06f));
        Check(builder.Held!.Cell == new Vector2I(18, 0), "or moves aside to where it fits");
        Check(builder.Drop(false) && hud.AsksForPicture, "and it asks for a picture too");
        Press(Key.Escape);
        await Pause(0.1);
        Check(plan.Wall([new(0, 11, 0, true)], null).Problem != null, "all of its wall has to stay");

        // ---- a clock ----
        builder.Take("clock");
        await PointAt(new(12.5f, 1.5f, 0.06f));
        Check(!builder.Drop(false), "a clock cannot hang over a painting");
        await PointAt(new(15.5f, 1.5f, 0.06f));
        Check(builder.Drop(false) && !hud.AsksForPicture, "it hangs on a wall as well, but does not ask for a picture");
        Check(plan.Wall([new(0, 15, 0, true)], null).Problem != null, "and its wall has to stay");
        _office.SetMode(Mode.View);
    }
}
