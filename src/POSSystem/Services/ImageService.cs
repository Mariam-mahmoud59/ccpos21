using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using POSSystem.Services.Interfaces;

namespace POSSystem.Services;

/// <summary>
/// Handles product image storage in local AppData folder.
/// </summary>
public class ImageService : IImageService
{
    private readonly string _imageDirectory;

    public ImageService()
    {
        _imageDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "POSSystem", "assets", "products");
        
        Directory.CreateDirectory(_imageDirectory);
    }

    /// <inheritdoc />
    public async Task<string?> SaveProductImageAsync(string sourceFilePath, Guid productId)
    {
        try
        {
            if (!File.Exists(sourceFilePath))
            {
                Debug.WriteLine($"[Image] Source file not found: {sourceFilePath}");
                return null;
            }

            // Get file extension
            var extension = Path.GetExtension(sourceFilePath).ToLowerInvariant();
            if (string.IsNullOrEmpty(extension))
            {
                extension = ".jpg";
            }

            // Create destination path
            var fileName = $"{productId}{extension}";
            var destPath = Path.Combine(_imageDirectory, fileName);

            // Copy file
            await Task.Run(() => File.Copy(sourceFilePath, destPath, overwrite: true));

            // Return relative path
            var relativePath = Path.Combine("assets", "products", fileName);
            Debug.WriteLine($"[Image] Saved product image: {relativePath}");
            return relativePath;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Image] Error saving image: {ex.Message}");
            return null;
        }
    }

    /// <inheritdoc />
    public string? GetImageAbsolutePath(string? relativePath)
    {
        if (string.IsNullOrEmpty(relativePath))
        {
            return null;
        }

        var basePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "POSSystem");
        
        var fullPath = Path.Combine(basePath, relativePath);
        return File.Exists(fullPath) ? fullPath : null;
    }

    /// <inheritdoc />
    public async Task<bool> DeleteProductImageAsync(string? relativePath)
    {
        if (string.IsNullOrEmpty(relativePath))
        {
            return false;
        }

        try
        {
            var fullPath = GetImageAbsolutePath(relativePath);
            if (fullPath != null && File.Exists(fullPath))
            {
                await Task.Run(() => File.Delete(fullPath));
                Debug.WriteLine($"[Image] Deleted: {relativePath}");
                return true;
            }
            return false;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Image] Delete error: {ex.Message}");
            return false;
        }
    }

    /// <inheritdoc />
    public string GetImageDirectory() => _imageDirectory;
}
