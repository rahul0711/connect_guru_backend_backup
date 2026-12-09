namespace Connect_Guru.Services
{
    /// <summary>
    /// Saves uploaded images under wwwroot/images/{folder}/ and returns the public relative URL.
    /// Only real image files are accepted (extension AND file signature are checked), the file name is
    /// generated server-side (the client's name is never used), and size is capped — so an uploaded
    /// .html/.svg can never be served back from our own domain.
    /// </summary>
    public class ImageStorageService
    {
        public const long MaxBytes = 5 * 1024 * 1024; // 5 MB

        private static readonly Dictionary<string, string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            [".jpg"] = ".jpg", [".jpeg"] = ".jpg", [".png"] = ".png", [".webp"] = ".webp", [".gif"] = ".gif",
        };

        private readonly IWebHostEnvironment _env;
        private readonly ILogger<ImageStorageService> _logger;

        public ImageStorageService(IWebHostEnvironment env, ILogger<ImageStorageService> logger)
        {
            _env = env;
            _logger = logger;
        }

        /// <summary>Returns an error message if the file is not an acceptable image, otherwise null.</summary>
        public static string? Validate(IFormFile? file)
        {
            if (file == null || file.Length == 0)
                return "Image file is empty.";
            if (file.Length > MaxBytes)
                return "Image is too large. Maximum size is 5 MB.";
            var ext = Path.GetExtension(file.FileName ?? string.Empty);
            if (string.IsNullOrEmpty(ext) || !AllowedExtensions.ContainsKey(ext))
                return "Only JPG, PNG, WEBP or GIF images are allowed.";

            using var stream = file.OpenReadStream();
            var header = new byte[12];
            var read = stream.Read(header, 0, header.Length);
            if (!HasImageSignature(header, read))
                return "The uploaded file is not a valid image.";
            return null;
        }

        /// <summary>Validates every file; returns the first error, or null when all are fine.</summary>
        public static string? ValidateAll(IEnumerable<IFormFile>? files)
        {
            if (files == null) return null;
            foreach (var f in files)
            {
                var err = Validate(f);
                if (err != null) return err;
            }
            return null;
        }

        private static bool HasImageSignature(byte[] h, int len)
        {
            if (len >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return true;                           // JPEG
            if (len >= 8 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47) return true;             // PNG
            if (len >= 6 && h[0] == 0x47 && h[1] == 0x49 && h[2] == 0x46 && h[3] == 0x38) return true;             // GIF8
            if (len >= 12 && h[0] == 0x52 && h[1] == 0x49 && h[2] == 0x46 && h[3] == 0x46
                          && h[8] == 0x57 && h[9] == 0x45 && h[10] == 0x42 && h[11] == 0x50) return true;          // RIFF....WEBP
            return false;
        }

        /// <summary>Saves a validated image and returns "/images/{folder}/{guid}{ext}". Call Validate first.</summary>
        public async Task<string> SaveAsync(IFormFile file, string folder)
        {
            var error = Validate(file);
            if (error != null)
                throw new InvalidOperationException(error);

            var ext = AllowedExtensions[Path.GetExtension(file.FileName)];
            var safeFolder = string.Concat(folder.Where(char.IsLetterOrDigit));
            var dir = Path.Combine(_env.WebRootPath, "images", safeFolder);
            Directory.CreateDirectory(dir);

            var fileName = $"{Guid.NewGuid():N}{ext}";
            await using (var fs = new FileStream(Path.Combine(dir, fileName), FileMode.CreateNew))
            {
                await file.CopyToAsync(fs);
            }
            return $"/images/{safeFolder}/{fileName}";
        }

        /// <summary>Best-effort delete of a file previously returned by SaveAsync. Ignores anything outside wwwroot/images.</summary>
        public void Delete(string? relativeUrl)
        {
            if (string.IsNullOrWhiteSpace(relativeUrl) || !relativeUrl.StartsWith("/images/")) return;
            try
            {
                var imagesRoot = Path.GetFullPath(Path.Combine(_env.WebRootPath, "images"));
                var full = Path.GetFullPath(Path.Combine(_env.WebRootPath, relativeUrl.TrimStart('/')));
                if (full.StartsWith(imagesRoot + Path.DirectorySeparatorChar) && File.Exists(full))
                    File.Delete(full);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not delete image {Url}", relativeUrl);
            }
        }

        public void DeleteAll(IEnumerable<string> relativeUrls)
        {
            foreach (var url in relativeUrls) Delete(url);
        }
    }
}
