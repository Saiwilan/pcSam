using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SamsungTvRemote
{
    public static class TrayIconHelper
    {
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        public static Icon CreateTrayIcon(ConnectionState state)
        {
            Color dotColor;
            switch (state)
            {
                case ConnectionState.Connected:
                    dotColor = Color.FromArgb(255, 255, 255); // Pure white = connected
                    break;
                case ConnectionState.Connecting:
                case ConnectionState.WaitingForApproval:
                    dotColor = Color.FromArgb(163, 163, 163); // Gray = pairing
                    break;
                case ConnectionState.Error:
                    dotColor = Color.FromArgb(115, 115, 115); // Dark gray = error/offline
                    break;
                default:
                    dotColor = Color.FromArgb(82, 82, 82); // Muted gray = standby
                    break;
            }

            using (Bitmap bmp = DrawRemoteIconBitmap(32, dotColor, true))
            {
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

        public static void SaveAppIconFile(string path)
        {
            int[] sizes = new int[] { 16, 32, 48, 256 };
            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                bw.Write((ushort)0); // Reserved
                bw.Write((ushort)1); // Icon type
                bw.Write((ushort)sizes.Length);

                byte[][] entries = new byte[sizes.Length][];
                for (int i = 0; i < sizes.Length; i++)
                {
                    int s = sizes[i];
                    using (Bitmap bmp = DrawRemoteIconBitmap(s, Color.FromArgb(255, 255, 255), false))
                    using (MemoryStream ms = new MemoryStream())
                    {
                        if (s >= 256)
                        {
                            // Vista+ 256x256 entries use PNG per Microsoft ICO spec
                            bmp.Save(ms, ImageFormat.Png);
                        }
                        else
                        {
                            // 16/32/48 use standard 32-bit BGRA DIB (universally compatible with .NET Icon & Win32)
                            WriteIconDibEntry(ms, bmp);
                        }
                        entries[i] = ms.ToArray();
                    }
                }

                int offset = 6 + (16 * sizes.Length);
                for (int i = 0; i < sizes.Length; i++)
                {
                    int s = sizes[i];
                    bw.Write((byte)(s >= 256 ? 0 : s));
                    bw.Write((byte)(s >= 256 ? 0 : s));
                    bw.Write((byte)0);
                    bw.Write((byte)0);
                    bw.Write((ushort)1);
                    bw.Write((ushort)32);
                    bw.Write((uint)entries[i].Length);
                    bw.Write((uint)offset);
                    offset += entries[i].Length;
                }

                for (int i = 0; i < sizes.Length; i++)
                {
                    bw.Write(entries[i]);
                }
            }
        }

        private static void WriteIconDibEntry(Stream stream, Bitmap bmp)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            int maskStride = ((w + 31) / 32) * 4;
            int xorSize = w * h * 4;
            int andSize = maskStride * h;

            BinaryWriter bw = new BinaryWriter(stream);
            // BITMAPINFOHEADER (40 bytes)
            bw.Write((uint)40);              // biSize
            bw.Write((int)w);                // biWidth
            bw.Write((int)(h * 2));          // biHeight (doubled for XOR + AND masks)
            bw.Write((ushort)1);             // biPlanes
            bw.Write((ushort)32);            // biBitCount
            bw.Write((uint)0);               // biCompression (BI_RGB)
            bw.Write((uint)(xorSize + andSize)); // biSizeImage
            bw.Write((int)0);                // biXPelsPerMeter
            bw.Write((int)0);                // biYPelsPerMeter
            bw.Write((uint)0);               // biClrUsed
            bw.Write((uint)0);               // biClrImportant

            // XOR bitmap data (bottom-up BGRA)
            for (int y = h - 1; y >= 0; y--)
            {
                for (int x = 0; x < w; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    bw.Write(c.B);
                    bw.Write(c.G);
                    bw.Write(c.R);
                    bw.Write(c.A);
                }
            }

            // AND mask (1 bit per pixel, bottom-up, 1 = transparent)
            for (int y = h - 1; y >= 0; y--)
            {
                byte[] row = new byte[maskStride];
                for (int x = 0; x < w; x++)
                {
                    if (bmp.GetPixel(x, y).A == 0)
                    {
                        row[x / 8] |= (byte)(0x80 >> (x % 8));
                    }
                }
                bw.Write(row);
            }
        }

        private static Bitmap DrawRemoteIconBitmap(int size, Color accentColor, bool showStatusDot)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.Clear(Color.Transparent);

                float scale = size / 32f;

                // Rounded matte black squircle background
                RectangleF bgRect = new RectangleF(1.5f * scale, 1.5f * scale, 29f * scale, 29f * scale);
                using (GraphicsPath bgPath = RoundedRect(bgRect, 8.0f * scale))
                using (LinearGradientBrush bgBrush = new LinearGradientBrush(
                    bgRect,
                    Color.FromArgb(32, 32, 32),
                    Color.FromArgb(8, 8, 8),
                    LinearGradientMode.Vertical))
                using (Pen borderPen = new Pen(Color.FromArgb(235, 235, 235), Math.Max(1f, 1.4f * scale)))
                {
                    g.FillPath(bgBrush, bgPath);
                    g.DrawPath(borderPen, bgPath);
                }

                // Minimalist physical remote silhouette inside
                RectangleF bodyRect = new RectangleF(9.5f * scale, 5.0f * scale, 13f * scale, 22.0f * scale);
                using (GraphicsPath bodyPath = RoundedRect(bodyRect, 4.8f * scale))
                using (SolidBrush bodyBrush = new SolidBrush(Color.FromArgb(248, 248, 248)))
                {
                    g.FillPath(bodyBrush, bodyPath);
                }

                // Power ring dot at top of remote
                using (SolidBrush pwrBrush = new SolidBrush(Color.FromArgb(20, 20, 20)))
                {
                    g.FillEllipse(pwrBrush, 14.3f * scale, 7.6f * scale, 3.4f * scale, 3.4f * scale);
                }

                // D-pad ring
                using (SolidBrush dpadBrush = new SolidBrush(Color.FromArgb(18, 18, 18)))
                {
                    g.FillEllipse(dpadBrush, 11.7f * scale, 12.6f * scale, 8.6f * scale, 8.6f * scale);
                }
                using (SolidBrush okBrush = new SolidBrush(Color.FromArgb(255, 255, 255)))
                {
                    g.FillEllipse(okBrush, 14.4f * scale, 15.3f * scale, 3.2f * scale, 3.2f * scale);
                }

                // Bottom volume/media dots
                using (SolidBrush btnBrush = new SolidBrush(Color.FromArgb(32, 32, 32)))
                {
                    g.FillEllipse(btnBrush, 12.0f * scale, 22.8f * scale, 2.4f * scale, 2.4f * scale);
                    g.FillEllipse(btnBrush, 17.6f * scale, 22.8f * scale, 2.4f * scale, 2.4f * scale);
                }

                // Live status indicator dot in bottom-right corner
                if (showStatusDot)
                {
                    using (SolidBrush ringBrush = new SolidBrush(Color.FromArgb(10, 10, 10)))
                    {
                        g.FillEllipse(ringBrush, 20.5f * scale, 20.5f * scale, 11.0f * scale, 11.0f * scale);
                    }
                    using (SolidBrush dotBrush = new SolidBrush(accentColor))
                    {
                        g.FillEllipse(dotBrush, 22.2f * scale, 22.2f * scale, 7.6f * scale, 7.6f * scale);
                    }
                }
            }
            return bmp;
        }

        private static GraphicsPath RoundedRect(RectangleF bounds, float radius)
        {
            float d = radius * 2f;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    public class DarkMenuColorTable : ProfessionalColorTable
    {
        public override Color MenuItemSelected { get { return Color.FromArgb(38, 38, 38); } }
        public override Color MenuItemBorder { get { return Color.FromArgb(90, 90, 90); } }
        public override Color MenuBorder { get { return Color.FromArgb(48, 48, 48); } }
        public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(38, 38, 38); } }
        public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(38, 38, 38); } }
        public override Color MenuItemPressedGradientBegin { get { return Color.FromArgb(24, 24, 24); } }
        public override Color MenuItemPressedGradientEnd { get { return Color.FromArgb(24, 24, 24); } }
        public override Color ToolStripDropDownBackground { get { return Color.FromArgb(12, 12, 12); } }
        public override Color ImageMarginGradientBegin { get { return Color.FromArgb(12, 12, 12); } }
        public override Color ImageMarginGradientMiddle { get { return Color.FromArgb(12, 12, 12); } }
        public override Color ImageMarginGradientEnd { get { return Color.FromArgb(12, 12, 12); } }
        public override Color SeparatorDark { get { return Color.FromArgb(40, 40, 40); } }
        public override Color SeparatorLight { get { return Color.FromArgb(40, 40, 40); } }
        public override Color CheckBackground { get { return Color.FromArgb(255, 255, 255); } }
        public override Color CheckSelectedBackground { get { return Color.FromArgb(220, 220, 220); } }
    }

    public class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkMenuColorTable())
        {
            this.RoundedEdges = true;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Color.FromArgb(245, 245, 245) : Color.FromArgb(110, 110, 110);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Color.FromArgb(180, 180, 180);
            base.OnRenderArrow(e);
        }
    }
}
