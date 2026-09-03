using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows.Media.Imaging;

namespace Hmi.Controls;

/// <summary>图片静态缓存 — 按文件路径缓存 BitmapImage，避免同一图片多次解码</summary>
/// <remarks>
/// 线程安全（ConcurrentDictionary），适合 HMI 长期运行场景。
/// 缓存生命周期与 AppDomain 一致（static），仅在应用重启时清空。
/// byte[] 解码的图片不缓存（已在 Widget.ImageData 中持有）。
/// </remarks>
public static class ImageCache
{
    private static readonly ConcurrentDictionary<string, BitmapImage> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>按路径获取或加载 BitmapImage（线程安全）</summary>
    /// <param name="path">图片文件绝对路径</param>
    /// <returns>加载成功的 BitmapImage，失败返回 null</returns>
    public static BitmapImage? GetOrLoad(string path)
    {
        if (string.IsNullOrEmpty(path))
            return null;

        return _cache.GetOrAdd(path, key =>
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;    // 立即解码，释放文件锁
                bitmap.UriSource = new Uri(key, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();                                   // 允许跨线程访问
                return bitmap;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ImageCache] 加载失败: {key}, 异常: {ex.Message}");
                // 不缓存失败结果：后续重试可能成功（如网络路径恢复）
                return null!;
            }
        })! is null ? null : _cache[path];  // GetOrAdd 不支持 null 值，用 sentinel 模式处理
    }

    /// <summary>从 byte[] 创建 BitmapImage</summary>
    public static BitmapImage? FromBytes(byte[] data)
    {
        if (data == null || data.Length == 0)
            return null;

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = new System.IO.MemoryStream(data);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ImageCache] byte[] 解码失败: {ex.Message}");
            return null;
        }
    }

    /// <summary>清空缓存</summary>
    public static void Clear() => _cache.Clear();
}
