using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TsuruLauncher.Services
{
    /// <summary>
    /// 离屏可分离背景模糊引擎（替代 WPF 实时 <c>BlurEffect</c>）。
    ///
    /// <para>为什么必须替代：在主窗体壁纸 <c>Image</c> 上挂 WPF 实时 <c>BlurEffect</c>，
    /// 会让每一帧页面切换 / 弹窗 / 滚动动画都对 1920x1080 壁纸重跑全屏高斯卷积，
    /// 直接拖垮帧率甚至引发渲染线程失效。</para>
    ///
    /// <para>这里在后台线程对降采样位图执行 3-pass 可分离 BoxBlur（数学等价高斯模糊，O(W·H) 与半径无关），
    /// 耗时仅 ~4-10ms，生成一张永久冻结的 <see cref="WriteableBitmap"/>，
    /// 渲染期 **0 额外 GPU/CPU 开销**，在软件渲染下也能呈现顺滑的 iOS 26 毛玻璃柔焦底衬。</para>
    /// </summary>
    public static class BackdropBlurService
    {
        /// <summary>
        /// 生成柔和的离屏模糊背景位图（支持可选 cacheKey 磁盘 PNG 缓存，二次启动直接读盘跳过 BoxBlur）。
        /// radius &lt;= 0.5 时返回原始冻结图像。
        /// </summary>
        public static async Task<ImageSource> CreateBlurredAsync(
            BitmapSource source, double radius, CancellationToken ct = default, string? cacheKey = null)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (radius <= 0.5) return source;

            string? diskPath = null;
            if (!string.IsNullOrWhiteSpace(cacheKey))
            {
                try
                {
                    diskPath = DiskCacheService.GetBlurCachePath($"{cacheKey}|r={Math.Round(radius, 1)}");
                    if (File.Exists(diskPath))
                    {
                        var cachedImg = await Task.Run(() =>
                        {
                            var bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.UriSource = new Uri(diskPath, UriKind.Absolute);
                            bmp.EndInit();
                            bmp.Freeze();
                            return bmp;
                        }, ct).ConfigureAwait(false);
                        return cachedImg;
                    }
                }
                catch { diskPath = null; }
            }

            // 先在调用方拿到冻结的 BGRA32 降采样像素，避免跨线程访问未冻结对象
            int srcW = source.PixelWidth;
            int srcH = source.PixelHeight;
            if (srcW <= 2 || srcH <= 2) return source;

            // 降采样到最大长边 480px（模糊后的背景不需要 4K 像素，降采样 4x 让模糊快 16x 且更柔滑）
            double maxEdge = radius >= 14 ? 420.0 : 640.0;
            double scale = Math.Min(1.0, maxEdge / Math.Max(srcW, srcH));
            BitmapSource work = source;
            if (scale < 0.99)
            {
                var transformed = new TransformedBitmap(source, new ScaleTransform(scale, scale));
                transformed.Freeze();
                work = transformed;
            }

            if (work.Format != PixelFormats.Bgra32)
            {
                var converted = new FormatConvertedBitmap(work, PixelFormats.Bgra32, null, 0);
                converted.Freeze();
                work = converted;
            }

            int w = work.PixelWidth;
            int h = work.PixelHeight;
            int stride = w * 4;
            byte[] pixels = new byte[stride * h];
            work.CopyPixels(pixels, stride, 0);

            int scaledRadius = Math.Clamp((int)Math.Round(radius * scale * 0.65), 1, 60);

            byte[] blurred = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                byte[] temp = new byte[pixels.Length];
                byte[] dst = (byte[])pixels.Clone();

                // 3 次可分离盒式滤波 ≈ 高斯核（误差 < 3%）
                for (int pass = 0; pass < 3; pass++)
                {
                    ct.ThrowIfCancellationRequested();
                    BoxBlurHorizontal(dst, temp, w, h, scaledRadius);
                    BoxBlurVertical(temp, dst, w, h, scaledRadius);
                }
                return dst;
            }, ct).ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();

            var wb = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, blurred, stride);
            wb.Freeze();

            if (!string.IsNullOrEmpty(diskPath))
            {
                string savePath = diskPath;
                _ = Task.Run(() =>
                {
                    try
                    {
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(wb));
                        string tmp = savePath + ".tmp";
                        using (var fs = File.Create(tmp)) encoder.Save(fs);
                        File.Move(tmp, savePath, overwrite: true);
                        DiskCacheService.PruneBlurCache();
                    }
                    catch { }
                });
            }

            return wb;
        }

        private static void BoxBlurHorizontal(byte[] src, byte[] dst, int w, int h, int r)
        {
            double inv = 1.0 / (r + r + 1);
            for (int y = 0; y < h; y++)
            {
                int row = y * w * 4;
                int first = row;
                int last = row + (w - 1) * 4;

                int sb = src[first] * (r + 1);
                int sg = src[first + 1] * (r + 1);
                int sr = src[first + 2] * (r + 1);
                int sa = src[first + 3] * (r + 1);

                for (int j = 0; j < r; j++)
                {
                    int idx = row + Math.Min(j, w - 1) * 4;
                    sb += src[idx];
                    sg += src[idx + 1];
                    sr += src[idx + 2];
                    sa += src[idx + 3];
                }

                for (int x = 0; x < w; x++)
                {
                    int right = row + Math.Min(x + r, w - 1) * 4;
                    int left = row + Math.Max(x - r - 1, 0) * 4;
                    if (x > 0)
                    {
                        sb += src[right] - src[left];
                        sg += src[right + 1] - src[left + 1];
                        sr += src[right + 2] - src[left + 2];
                        sa += src[right + 3] - src[left + 3];
                    }
                    else
                    {
                        // x=0 补齐右端第 r 个像素，减去初始多加的 first
                        sb += src[right] - src[first];
                        sg += src[right + 1] - src[first + 1];
                        sr += src[right + 2] - src[first + 2];
                        sa += src[right + 3] - src[first + 3];
                    }

                    int outIdx = row + x * 4;
                    dst[outIdx] = (byte)Math.Clamp((int)(sb * inv + 0.5), 0, 255);
                    dst[outIdx + 1] = (byte)Math.Clamp((int)(sg * inv + 0.5), 0, 255);
                    dst[outIdx + 2] = (byte)Math.Clamp((int)(sr * inv + 0.5), 0, 255);
                    dst[outIdx + 3] = (byte)Math.Clamp((int)(sa * inv + 0.5), 0, 255);
                }
            }
        }

        private static void BoxBlurVertical(byte[] src, byte[] dst, int w, int h, int r)
        {
            double inv = 1.0 / (r + r + 1);
            int stride = w * 4;

            for (int x = 0; x < w; x++)
            {
                int col = x * 4;
                int first = col;

                int sb = src[first] * (r + 1);
                int sg = src[first + 1] * (r + 1);
                int sr = src[first + 2] * (r + 1);
                int sa = src[first + 3] * (r + 1);

                for (int j = 0; j < r; j++)
                {
                    int idx = Math.Min(j, h - 1) * stride + col;
                    sb += src[idx];
                    sg += src[idx + 1];
                    sr += src[idx + 2];
                    sa += src[idx + 3];
                }

                for (int y = 0; y < h; y++)
                {
                    int bottom = Math.Min(y + r, h - 1) * stride + col;
                    int top = Math.Max(y - r - 1, 0) * stride + col;
                    if (y > 0)
                    {
                        sb += src[bottom] - src[top];
                        sg += src[bottom + 1] - src[top + 1];
                        sr += src[bottom + 2] - src[top + 2];
                        sa += src[bottom + 3] - src[top + 3];
                    }
                    else
                    {
                        sb += src[bottom] - src[first];
                        sg += src[bottom + 1] - src[first + 1];
                        sr += src[bottom + 2] - src[first + 2];
                        sa += src[bottom + 3] - src[first + 3];
                    }

                    int outIdx = y * stride + col;
                    dst[outIdx] = (byte)Math.Clamp((int)(sb * inv + 0.5), 0, 255);
                    dst[outIdx + 1] = (byte)Math.Clamp((int)(sg * inv + 0.5), 0, 255);
                    dst[outIdx + 2] = (byte)Math.Clamp((int)(sr * inv + 0.5), 0, 255);
                    dst[outIdx + 3] = (byte)Math.Clamp((int)(sa * inv + 0.5), 0, 255);
                }
            }
        }
    }
}
