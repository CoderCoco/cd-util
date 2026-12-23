using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>
/// The disc map's spiral as a picture: each pixel asked which turns of the line reach it and what
/// the sector there is. The work follows the number of pixels, whatever the zoom or the runs.
/// </summary>
// @spec UI-166, UI-167, UI-222
public static class DiscMapRaster
{
    // Turns closer than this are painted solid, or the gaps between them make patterns of their own.
    private const double SeparateTurns = 4;
    private const double NarrowestSpot = 3;

    /// <param name="pixelsPerUnit">Pixels of the picture to a screen unit of the view.</param>
    /// <param name="colours">The colour of each status, in their order, as opaque 32-bit ARGB.</param>
    /// <param name="pixels">Filled with premultiplied ARGB, row by row; empty where no line is.</param>
    public static void Paint(
        DiscMap map, DiscMapView view, double pixelsPerUnit, int width, int height, int[] colours, int[] pixels)
    {
        Array.Clear(pixels, 0, width * height);
        var spiral = DiscSpiral.Of(map);
        var linePixels = DiscMapGeometry.LineLength(spiral) * view.Scale;
        var strokes = DiscMapGeometry.Strokes(map, linePixels).ToArray();
        if (strokes.Length == 0)
        {
            return;
        }

        var starts = strokes.Select(s => s.From).ToArray();

        // All in screen units from here, one pixel of the picture being so much of one.
        var spacing = DiscMapGeometry.TurnSpacing * view.Scale;
        var line = spacing < SeparateTurns ? spacing + 0.5 : spacing * 0.85;
        var spot = Math.Max(NarrowestSpot, line);
        var pixel = 1 / pixelsPerUnit;
        var reach = spot / 2 + pixel / 2;
        var inner = spiral.Inner - reach / view.Scale;
        var outer = spiral.Outer + reach / view.Scale;
        // Worked out once: these are asked of every pixel.
        var step = pixel / view.Scale;
        var left = view.ToDisc(new MapPoint(pixel / 2, pixel / 2));

        // Half the processors, leaving room for a rip under way.
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
        Parallel.For(0, height, options, y =>
        {
            Span<int> found = stackalloc int[16];
            Span<double> covered = stackalloc double[16];
            var down = left.Y + y * step;
            var index = 0;
            for (var x = 0; x < width; x++)
            {
                var across = left.X + x * step;
                var radius = Math.Sqrt(across * across + down * down);
                if (radius < inner || radius > outer)
                {
                    continue;
                }

                var turned = Math.Atan2(across, -down) / (2 * Math.PI);
                if (turned < 0)
                {
                    turned += 1;
                }

                var at = (radius - spiral.Inner) / DiscMapGeometry.TurnSpacing - turned;
                var from = Math.Max(0, (int)Math.Ceiling(at - reach / spacing));
                var to = (int)Math.Floor(Math.Min(spiral.TurnCount - turned, at + reach / spacing));
                var count = 0;
                for (var turn = from; turn <= to && count < found.Length; turn++)
                {
                    var share = DiscMapGeometry.ShareOfTurn(spiral, turn + turned);
                    // Neighbouring pixels mostly lie in the same stroke.
                    if (share < starts[index] || (index + 1 < starts.Length && share >= starts[index + 1]))
                    {
                        index = Index(starts, share);
                    }

                    var status = strokes[index].Status;
                    var half = (status >= DiscMapStatus.Unsettled ? spot : line) / 2;
                    var cover = Math.Min(1, (half - Math.Abs(at - turn) * spacing) / pixel + 0.5);
                    if (cover <= 0)
                    {
                        continue;
                    }

                    // Kept in the order of the statuses, which paints every spot over the audio around it.
                    var place = count++;
                    for (; place > 0 && found[place - 1] > (int)status; place--)
                    {
                        found[place] = found[place - 1];
                        covered[place] = covered[place - 1];
                    }

                    found[place] = (int)status;
                    covered[place] = cover;
                }

                // Most pixels are wholly one colour, or clear of the line.
                if (count == 0 || covered[count - 1] >= 1)
                {
                    pixels[y * width + x] = count == 0 ? 0 : colours[found[count - 1]];
                    continue;
                }

                double alpha = 0, red = 0, green = 0, blue = 0;
                for (var i = 0; i < count; i++)
                {
                    var colour = colours[found[i]];
                    var part = covered[i];
                    alpha = part * 255 + alpha * (1 - part);
                    red = part * ((colour >> 16) & 0xFF) + red * (1 - part);
                    green = part * ((colour >> 8) & 0xFF) + green * (1 - part);
                    blue = part * (colour & 0xFF) + blue * (1 - part);
                }

                pixels[y * width + x] =
                    ((int)(alpha + 0.5) << 24) | ((int)(red + 0.5) << 16) | ((int)(green + 0.5) << 8) | (int)(blue + 0.5);
            }
        });
    }

    /// <summary>The stroke that holds a share of the line: the last that starts at or before it.</summary>
    private static int Index(double[] starts, double share)
    {
        var index = Array.BinarySearch(starts, share);
        return index >= 0 ? index : Math.Max(0, ~index - 1);
    }
}
