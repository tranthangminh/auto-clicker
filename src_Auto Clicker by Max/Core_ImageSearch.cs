using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ModernAutoClicker
{
    /// <summary>
    /// Finds a template image inside a picture. The answer is the spot with the lowest total colour error the similarity allows,
    /// and the first one from the top left when several are equal. Template pixels that are mostly transparent are ignored.
    /// </summary>
    public static class ImageSearch
    {
        private const int MinVisibleAlpha = 50;
        private const int MaxPixelError = 765; // 3 channels x 255
        private const int RgbMask = 0xFFFFFF;
        private const int ColorGroupMask = 0xE0E0E0; // Close shades count as one colour, so noise does not make a common colour look rare

        private const int ColorSamples = 20000; // Source pixels looked at to learn which template colours are rare in it
        private const int ScoutPixels = 24;
        private const int PixelsBetweenLimitChecks = 16;
        private const int MaxThreads = 4;

        private class Template
        {
            public int Width;
            public int Height;
            public int[] Offsets; // Of each visible pixel from the top left corner, in source pixels, rarest colours first
            public int[] Colors;
            public short[] Lights; // Red + green + blue
            public int[] AnchorOffsets;
            public int[] AnchorColors;
        }

        /// <param name="keepSearching">Checked on every row; the search gives up without a result once it returns false. Null searches to the end.</param>
        /// <param name="foundSimilarity">How alike the found spot is, in percent.</param>
        public static bool Find(Bitmap source, Bitmap template, int similarityPercent, Func<bool> keepSearching, out Point foundCenter, out double foundSimilarity)
        {
            foundCenter = Point.Empty;
            foundSimilarity = 0;
            if (source == null || template == null) return false;

            int width = source.Width;
            int height = source.Height;
            if (width < template.Width || height < template.Height) return false;

            int[] pixels = ReadPixels(source);
            Template t = Prepare(ReadPixels(template), template.Width, template.Height, pixels, width);
            if (t.Offsets.Length == 0) return false;

            int position = FindExact(pixels, width, height, t, keepSearching);
            long error = 0;
            if (position < 0) position = FindClosest(pixels, width, height, t, Math.Max(50, Math.Min(100, similarityPercent)), keepSearching, out error);
            if (position < 0) return false;

            foundCenter = new Point(position % width + t.Width / 2, position / width + t.Height / 2);
            foundSimilarity = 100.0 - error * 100.0 / ((double)MaxPixelError * t.Offsets.Length);
            return true;
        }

        private static int[] ReadPixels(Bitmap bmp)
        {
            int width = bmp.Width;
            int height = bmp.Height;
            int[] pixels = new int[width * height];
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < height; y++)
                {
                    Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), pixels, y * width, width);
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            return pixels;
        }

        private static Template Prepare(int[] templatePixels, int width, int height, int[] source, int sourceWidth)
        {
            Dictionary<int, int> colorCounts = new Dictionary<int, int>();
            int stride = Math.Max(1, source.Length / ColorSamples) | 1; // Odd, so an even picture width does not make every sample fall in the same columns
            for (int i = 0; i < source.Length; i += stride)
            {
                int color = source[i] & ColorGroupMask;
                int count;
                colorCounts.TryGetValue(color, out count);
                colorCounts[color] = count + 1;
            }

            List<int> visible = new List<int>(templatePixels.Length);
            for (int i = 0; i < templatePixels.Length; i++)
            {
                if (IsVisible(templatePixels[i])) visible.Add(i);
            }

            // Pixels whose colour the source rarely has rule out a wrong spot soonest. Equally rare ones are taken from all over
            // the template, because neighbours tend to be right or wrong together.
            int[] order = visible.ToArray();
            long[] keys = new long[order.Length];
            for (int i = 0; i < order.Length; i++)
            {
                int count;
                colorCounts.TryGetValue(templatePixels[order[i]] & ColorGroupMask, out count);
                uint scattered = unchecked((uint)order[i] * 2654435761u);
                keys[i] = ((long)count << 32) | scattered;
            }
            Array.Sort(keys, order);

            Template t = new Template { Width = width, Height = height, Offsets = new int[order.Length], Colors = new int[order.Length], Lights = new short[order.Length] };
            for (int i = 0; i < order.Length; i++)
            {
                t.Offsets[i] = (order[i] / width) * sourceWidth + order[i] % width;
                t.Colors[i] = templatePixels[order[i]];
                t.Lights[i] = Light(t.Colors[i]);
            }

            int[] anchorX = new int[] { width / 4, width * 3 / 4, width / 2, width / 4, width * 3 / 4 };
            int[] anchorY = new int[] { height / 4, height / 4, height / 2, height * 3 / 4, height * 3 / 4 };
            List<int> anchorOffsets = new List<int>();
            List<int> anchorColors = new List<int>();
            for (int a = 0; a < anchorX.Length; a++)
            {
                int color = templatePixels[anchorY[a] * width + anchorX[a]];
                if (!IsVisible(color)) continue;
                anchorOffsets.Add(anchorY[a] * sourceWidth + anchorX[a]);
                anchorColors.Add(color);
            }
            t.AnchorOffsets = anchorOffsets.ToArray();
            t.AnchorColors = anchorColors.ToArray();
            return t;
        }

        private static bool IsVisible(int argb)
        {
            return ((argb >> 24) & 0xFF) >= MinVisibleAlpha;
        }

        // Most images on screen are pixel for pixel the captured template, and the first such spot is always the answer
        private static int FindExact(int[] source, int width, int height, Template t, Func<bool> keepSearching)
        {
            int[] offsets = t.Offsets;
            int[] colors = t.Colors;
            int firstOffset = offsets[0];
            int firstColor = colors[0];

            for (int y = 0; y <= height - t.Height; y++)
            {
                if (keepSearching != null && !keepSearching()) return -1;

                int rowEnd = y * width + width - t.Width;
                for (int position = y * width; position <= rowEnd; position++)
                {
                    if (((source[position + firstOffset] ^ firstColor) & RgbMask) != 0) continue;

                    int i = 1;
                    while (i < offsets.Length && ((source[position + offsets[i]] ^ colors[i]) & RgbMask) == 0) i++;
                    if (i == offsets.Length) return position;
                }
            }
            return -1;
        }

        private class ClosestSearch
        {
            public int[] Source;
            public short[] Lights;
            public int Width;
            public int LastRow;
            public Template Template;
            public int AnchorTolerance;
            public Func<bool> KeepSearching;
            public long Limit; // A spot must stay below this; shared by the threads and only ever lowered
        }

        private static int FindClosest(int[] source, int width, int height, Template t, int similarityPercent, Func<bool> keepSearching, out long foundError)
        {
            double errorPerPixel = ((100 - similarityPercent) / 100.0) * MaxPixelError;
            short[] lights = new short[source.Length];
            for (int i = 0; i < source.Length; i++) lights[i] = Light(source[i]);

            ClosestSearch search = new ClosestSearch
            {
                Source = source,
                Lights = lights,
                Width = width,
                LastRow = height - t.Height,
                Template = t,
                AnchorTolerance = (int)(errorPerPixel * 1.5) + 35,
                KeepSearching = keepSearching,
                Limit = (long)(errorPerPixel * t.Offsets.Length) + 1
            };

            // The rows are dealt out in turn, so every thread gets its share of the busy parts of the picture
            int threads = Math.Max(1, Math.Min(MaxThreads, Environment.ProcessorCount / 2));
            Parallel.For(0, threads, first => FindCandidate(search, first, threads));

            int[] positions = new int[threads];
            long[] errors = new long[threads];
            Parallel.For(0, threads, first => FindClosestInRows(search, first, threads, out positions[first], out errors[first]));

            int found = -1;
            foundError = 0;
            for (int i = 0; i < threads; i++)
            {
                if (positions[i] < 0) continue;
                if (found >= 0 && (errors[i] > foundError || (errors[i] == foundError && positions[i] > found))) continue;
                found = positions[i];
                foundError = errors[i];
            }
            return keepSearching == null || keepSearching() ? found : -1;
        }

        // A quick look at a few pixels of every spot finds a good candidate early. Its error becomes the limit for the full pass,
        // which then drops nearly every other spot after a handful of pixels.
        private static void FindCandidate(ClosestSearch search, int firstRow, int rowStep)
        {
            Template t = search.Template;
            int scoutPixels = Math.Min(ScoutPixels, t.Offsets.Length);
            int bestScout = int.MaxValue;
            for (int y = firstRow; y <= search.LastRow; y += rowStep)
            {
                if (search.KeepSearching != null && !search.KeepSearching()) return;

                int rowEnd = y * search.Width + search.Width - t.Width;
                for (int position = y * search.Width; position <= rowEnd; position++)
                {
                    if (!AnchorsMatch(search.Source, position, t, search.AnchorTolerance)) continue;

                    int scout = 0;
                    for (int i = 0; i < scoutPixels && scout < bestScout; i++) scout += Math.Abs(search.Lights[position + t.Offsets[i]] - t.Lights[i]);
                    if (scout >= bestScout) continue;

                    bestScout = scout;
                    long limit = Interlocked.Read(ref search.Limit);
                    long error;
                    if (IsBelow(search, position, limit, out error)) LowerLimit(search, error + 1); // The full pass must meet this spot again: an equally good one before it comes first
                }
            }
        }

        private static void FindClosestInRows(ClosestSearch search, int firstRow, int rowStep, out int found, out long foundError)
        {
            Template t = search.Template;
            found = -1;
            foundError = 0;
            for (int y = firstRow; y <= search.LastRow; y += rowStep)
            {
                if (search.KeepSearching != null && !search.KeepSearching()) return;

                long limit = Interlocked.Read(ref search.Limit);
                if (found >= 0) limit = Math.Min(limit, foundError);
                int rowEnd = y * search.Width + search.Width - t.Width;
                for (int position = y * search.Width; position <= rowEnd; position++)
                {
                    if (!AnchorsMatch(search.Source, position, t, search.AnchorTolerance)) continue;

                    long error;
                    if (!IsBelow(search, position, limit, out error)) continue;

                    found = position;
                    foundError = error;
                    limit = error;
                    LowerLimit(search, error + 1); // Another thread may hold an equally good spot that comes first
                }
            }
        }

        private static void LowerLimit(ClosestSearch search, long limit)
        {
            long current = Interlocked.Read(ref search.Limit);
            while (limit < current)
            {
                long seen = Interlocked.CompareExchange(ref search.Limit, limit, current);
                if (seen == current) return;
                current = seen;
            }
        }

        private static bool AnchorsMatch(int[] source, int position, Template t, int tolerance)
        {
            int[] offsets = t.AnchorOffsets;
            int[] colors = t.AnchorColors;
            for (int a = 0; a < offsets.Length; a++)
            {
                if (PixelError(source[position + offsets[a]], colors[a]) > tolerance) return false;
            }
            return true;
        }

        // The difference in light never exceeds the colour error and is much cheaper to add up, so it rules spots out first
        private static bool IsBelow(ClosestSearch search, int position, long limit, out long error)
        {
            int[] offsets = search.Template.Offsets;
            short[] lights = search.Template.Lights;
            short[] sourceLights = search.Lights;
            error = 0;
            int i = 0;
            while (i < offsets.Length)
            {
                int end = Math.Min(offsets.Length, i + PixelsBetweenLimitChecks);
                int part = 0;
                for (; i < end; i++)
                {
                    int difference = sourceLights[position + offsets[i]] - lights[i];
                    part += difference < 0 ? -difference : difference;
                }
                error += part;
                if (error >= limit) return false;
            }

            int[] source = search.Source;
            int[] colors = search.Template.Colors;
            error = 0;
            i = 0;
            while (i < offsets.Length)
            {
                int end = Math.Min(offsets.Length, i + PixelsBetweenLimitChecks);
                int part = 0;
                for (; i < end; i++) part += PixelError(source[position + offsets[i]], colors[i]);
                error += part;
                if (error >= limit) return false;
            }
            return true;
        }

        private static short Light(int color)
        {
            return (short)((color & 0xFF) + ((color >> 8) & 0xFF) + ((color >> 16) & 0xFF));
        }

        private static int PixelError(int a, int b)
        {
            int blue = (a & 0xFF) - (b & 0xFF);
            int green = ((a >> 8) & 0xFF) - ((b >> 8) & 0xFF);
            int red = ((a >> 16) & 0xFF) - ((b >> 16) & 0xFF);
            return (blue < 0 ? -blue : blue) + (green < 0 ? -green : green) + (red < 0 ? -red : red);
        }
    }
}
