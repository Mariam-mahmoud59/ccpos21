using System;
using System.Threading.Tasks;

namespace POSSystem.Services.Interfaces;

/// <summary>
/// Service for handling product images.
/// Copies images to local storage and returns relative paths.
/// </summary>
public interface IImageService
{
    /// <summary>
    /// Saves a product image to local storage.
    /// </summary>
    /// <param name="sourceFilePath">Full path to the source image file.</param>
    /// <param name="productId">Product ID to associate with the image.</param>
    /// <returns>Relative path to saved image, or null if failed.</returns>
    Task<string?> SaveProductImageAsync(string sourceFilePath, Guid productId);

    /// <summary>
    /// Gets the absolute path for a relative image path.
    /// </summary>
    /// <param name="relativePath">Relative path stored in Product.ImagePath.</param>
    /// <returns>Full absolute path, or null if not found.</returns>
    string? GetImageAbsolutePath(string? relativePath);

    /// <summary>
    /// Deletes a product image from storage.
    /// </summary>
    /// <param name="relativePath">Relative path to delete.</param>
    Task<bool> DeleteProductImageAsync(string? relativePath);

    /// <summary>
    /// Gets the directory where product images are stored.
    /// </summary>
    string GetImageDirectory();
}
