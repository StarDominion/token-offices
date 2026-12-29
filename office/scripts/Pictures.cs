using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Godot;

namespace AiOffice;

/// <summary>Why a picture cannot be shown, in words for the user.</summary>
public sealed class PictureException(string message) : Exception(message);

/// <summary>
/// Pictures from the web for paintings. A copy of each is kept on disk, so that they are there without a
/// connection too, and when an address stops working.
/// </summary>
public static class Pictures
{
    private const int MaxBytes = 25 * 1024 * 1024, MaxSide = 1024;

    private static readonly System.Net.Http.HttpClient Web = MakeClient();
    private static readonly Dictionary<string, Texture2D> Known = new();

    private static string Folder => Path.Combine(Bridge.Home, "pictures");
    private static string FileFor(string url) => Path.Combine(Folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))));

    private static System.Net.Http.HttpClient MakeClient()
    {
        var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = MaxBytes };
        // Some sites refuse clients without a name, and some send newer formats unless told what is wanted.
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; PictureLoader/1.0)");
        client.DefaultRequestHeaders.Accept.ParseAdd("image/png, image/jpeg, image/webp, image/bmp, */*;q=0.1");
        return client;
    }

    /// <summary>
    /// The picture at an address. With <paramref name="fresh"/> it is downloaded even if there is a copy.
    /// Throws a <see cref="PictureException"/> when there is no picture to be had.
    /// </summary>
    public static async Task<Texture2D> Get(string url, bool fresh = false)
    {
        if (!fresh && Known.TryGetValue(url, out var known)) return known;
        var data = fresh ? null : await ReadCopy(url);
        var isCopy = data != null;
        data ??= await Download(url);
        var image = await Task.Run(() => Decode(data));
        if (!isCopy) await KeepCopy(url, data);
        return Known[url] = ImageTexture.CreateFromImage(image);
    }

    private static async Task<byte[]> Download(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps)
            throw new PictureException("That is not a web address. It should begin with https://");
        try
        {
            using var answer = await Web.GetAsync(address);
            if (!answer.IsSuccessStatusCode) throw new PictureException($"The site did not give out the image (error {(int)answer.StatusCode}).");
            if (answer.Content.Headers.ContentType?.MediaType == "text/html")
                throw new PictureException("That is the address of a web page. Right-click the image there and copy the address of the image itself.");
            return await answer.Content.ReadAsByteArrayAsync();
        }
        catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            throw new PictureException($"The image is too big. It can have up to {MaxBytes / 1024 / 1024} MB.");
        }
        catch (HttpRequestException)
        {
            throw new PictureException("The site could not be reached.");
        }
        catch (TaskCanceledException)
        {
            throw new PictureException("The site took too long to answer.");
        }
    }

    /// <summary>Goes by what is in the file, as names and headers are often wrong.</summary>
    private static Image Decode(byte[] data)
    {
        bool Has(int at, string text) => data.Length >= at + text.Length && Encoding.Latin1.GetString(data, at, text.Length) == text;
        var image = new Image();
        var result = Has(0, "\u0089PNG") ? image.LoadPngFromBuffer(data)
            : Has(0, "\u00ff\u00d8\u00ff") ? image.LoadJpgFromBuffer(data)
            : Has(0, "RIFF") && Has(8, "WEBP") ? image.LoadWebpFromBuffer(data)
            : Has(0, "BM") ? image.LoadBmpFromBuffer(data)
            : throw new PictureException("This kind of file cannot be shown. PNG, JPEG, WebP and BMP images can.");
        if (result != Error.Ok || image.IsEmpty()) throw new PictureException("The image is damaged and cannot be shown.");

        var longest = Math.Max(image.GetWidth(), image.GetHeight());
        if (longest > MaxSide)
            image.Resize(Math.Max(1, image.GetWidth() * MaxSide / longest), Math.Max(1, image.GetHeight() * MaxSide / longest), Image.Interpolation.Lanczos);
        if (image.DetectAlpha() != Image.AlphaMode.None)
        {
            // What is see-through becomes white, like paper.
            image.Convert(Image.Format.Rgba8);
            var paper = Image.CreateEmpty(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgba8);
            paper.Fill(Colors.White);
            paper.BlendRect(image, new(Vector2I.Zero, image.GetSize()), Vector2I.Zero);
            image = paper;
        }
        image.GenerateMipmaps();
        return image;
    }

    private static async Task<byte[]?> ReadCopy(string url)
    {
        try
        {
            return File.Exists(FileFor(url)) ? await File.ReadAllBytesAsync(FileFor(url)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static async Task KeepCopy(string url, byte[] data)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            await File.WriteAllBytesAsync(FileFor(url), data);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"A picture could not be saved: {e.Message}");
        }
    }

    /// <summary>What a painting shows before it is given a picture: the sun setting behind hills.</summary>
    public static Texture2D Sunset(float aspect)
    {
        const int height = 144;
        var width = Mathf.RoundToInt(height * aspect);
        return Sunsets.TryGetValue(width, out var known) ? known : Sunsets[width] = PaintSunset(width, height);
    }

    private static readonly Dictionary<int, Texture2D> Sunsets = new();

    private static ImageTexture PaintSunset(int width, int height)
    {
        var image = Image.CreateEmpty(width, height, false, Image.Format.Rgb8);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var color = new Color("4a5d8f").Lerp(new("f6b27a"), MathF.Min(1, y / 95f));
                if (new Vector2(x - width * 0.65f, y - 72).Length() < 17) color = new("ffe9b8");
                if (y > 88 + 10 * MathF.Sin(x * 0.045f)) color = new("7d6a8c");
                if (y > 108 + 9 * MathF.Sin(x * 0.03f + 2)) color = new("3f4d63");
                image.SetPixel(x, y, color);
            }
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }
}
