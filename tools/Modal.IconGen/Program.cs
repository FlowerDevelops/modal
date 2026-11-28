// Renders the ModalLogo control into a multi-resolution Windows .ico (PNG-compressed entries).
//
//   dotnet run --project tools/Modal.IconGen -- <output.ico> [extra PNG output folder]

using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Modal.UI.Controls;

var output = args.Length > 0 ? args[0] : "modal.ico";
var pngFolder = args.Length > 1 ? args[1] : null;

AppBuilder.Configure<Application>()
    .UseSkia()
    .UseHarfBuzz()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
var images = new List<(int Size, byte[] Png)>();

foreach (var size in sizes)
{
    var logo = new ModalLogo { Width = size, Height = size };
    logo.Measure(new Size(size, size));
    logo.Arrange(new Rect(0, 0, size, size));

    using var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
    bitmap.Render(logo);
    using var ms = new MemoryStream();
#pragma warning disable CS0618 // PNG defaults are what we want; the new options overload isn't documented yet
    bitmap.Save(ms);
#pragma warning restore CS0618
    images.Add((size, ms.ToArray()));

    if (pngFolder is not null)
    {
        Directory.CreateDirectory(pngFolder);
        File.WriteAllBytes(Path.Combine(pngFolder, $"modal-{size}.png"), ms.ToArray());
    }
}

// ICONDIR + ICONDIRENTRY[] + PNG payloads
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
using (var file = File.Create(output))
using (var writer = new BinaryWriter(file))
{
    writer.Write((ushort)0);
    writer.Write((ushort)1);
    writer.Write((ushort)images.Count);

    var offset = 6 + 16 * images.Count;
    foreach (var (size, png) in images)
    {
        writer.Write((byte)(size >= 256 ? 0 : size));
        writer.Write((byte)(size >= 256 ? 0 : size));
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(png.Length);
        writer.Write(offset);
        offset += png.Length;
    }
    foreach (var (_, png) in images) writer.Write(png);
}

Console.WriteLine($"Wrote {output} ({images.Count} sizes)");
