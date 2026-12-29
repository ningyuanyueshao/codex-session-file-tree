using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class MakeIcon
{
    [System.STAThread]
    static void Main(string[] args)
    {
        var image = (DrawingImage)XamlReader.Load(Assembly.GetExecutingAssembly().GetManifestResourceStream("Logo.xaml"));
        int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
        using (var file = File.Create(args[0]))
        using (var header = new BinaryWriter(file))
        using (var images = new MemoryStream())
        {
            header.Write((short)0);
            header.Write((short)1);
            header.Write((short)sizes.Length);
            foreach (int n in sizes)
            {
                var visual = new DrawingVisual();
                using (var g = visual.RenderOpen()) g.DrawImage(image, new Rect(0, 0, n, n));
                var target = new RenderTargetBitmap(n, n, 96, 96, PixelFormats.Pbgra32);
                target.Render(visual);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(target));
                int offset = (int)images.Position;
                using (var part = new MemoryStream())
                {
                    png.Save(part);
                    part.WriteTo(images);
                }
                header.Write((byte)n);
                header.Write((byte)n);
                header.Write((short)0);
                header.Write((short)1);
                header.Write((short)32);
                header.Write((int)images.Position - offset);
                header.Write(6 + 16 * sizes.Length + offset);
            }
            images.WriteTo(file);
        }
    }
}
