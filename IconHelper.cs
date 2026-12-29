using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace NetTray
{
    public static class IconHelper
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public static Icon CreateTrayIcon(int size, bool busy)
        {
            using (Bitmap bmp = new Bitmap(size, size))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);

                    float s = size;
                    float pad = s * 0.06f;
                    float rectSize = s - pad * 2f;
                    float radius = s * 0.22f;

                    Color bgTop = busy
                        ? Color.FromArgb(255, 198, 120, 24)
                        : Color.FromArgb(255, 18, 92, 134);
                    Color bgBottom = busy
                        ? Color.FromArgb(255, 150, 82, 12)
                        : Color.FromArgb(255, 12, 54, 88);
                    Color accent = busy
                        ? Color.FromArgb(255, 255, 232, 150)
                        : Color.FromArgb(255, 86, 224, 210);

                    using (GraphicsPath path = CreateRoundedRect(pad, pad, rectSize, rectSize, radius))
                    {
                        using (LinearGradientBrush bgBrush = new LinearGradientBrush(
                            new RectangleF(pad, pad, rectSize, rectSize),
                            bgTop, bgBottom, LinearGradientMode.Vertical))
                        {
                            g.FillPath(bgBrush, path);
                        }
                        using (Pen borderPen = new Pen(Color.FromArgb(140, 255, 255, 255), Math.Max(1f, s * 0.04f)))
                        {
                            g.DrawPath(borderPen, path);
                        }
                    }

                    // Draw stylized network switch / dual-node glyph
                    float cx = s * 0.50f;
                    float topY = s * 0.30f;
                    float botY = s * 0.69f;
                    float leftX = s * 0.29f;
                    float rightX = s * 0.71f;
                    float midY = s * 0.50f;
                    float lineW = Math.Max(1.3f, s * 0.085f);

                    using (Pen linePen = new Pen(Color.White, lineW))
                    {
                        linePen.StartCap = LineCap.Round;
                        linePen.EndCap = LineCap.Round;
                        g.DrawLine(linePen, cx, topY, cx, midY);
                        g.DrawLine(linePen, leftX, midY, rightX, midY);
                        g.DrawLine(linePen, leftX, midY, leftX, botY);
                        g.DrawLine(linePen, rightX, midY, rightX, botY);
                    }

                    float nodeR = s * 0.12f;
                    DrawNode(g, cx, topY, nodeR, accent);
                    DrawNode(g, leftX, botY, nodeR, Color.White);
                    DrawNode(g, rightX, botY, nodeR, Color.White);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        private static void DrawNode(Graphics g, float cx, float cy, float radius, Color color)
        {
            using (SolidBrush brush = new SolidBrush(color))
            {
                g.FillEllipse(brush, cx - radius, cy - radius, radius * 2f, radius * 2f);
            }
        }

        private static GraphicsPath CreateRoundedRect(float x, float y, float w, float h, float r)
        {
            float d = r * 2f;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
