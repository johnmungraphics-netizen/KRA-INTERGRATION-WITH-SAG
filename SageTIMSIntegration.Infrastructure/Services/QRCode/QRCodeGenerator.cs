using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using QRCoder;

namespace SageTIMSIntegration.Infrastructure.Services.QRCode
{
    public class QRCodeGenerator
    {
        private readonly ILogger<QRCodeGenerator> _logger;
        private readonly string _basePath;

        public QRCodeGenerator(ILogger<QRCodeGenerator> logger, string basePath)
        {
            _logger = logger;
            _basePath = basePath;
        }

        public async Task<string> GenerateQRCode(string qrData, string documentNumber)
        {
            try
            {
                var generator = new QRCoder.QRCodeGenerator();
                var qrCodeData = generator.CreateQrCode(qrData, QRCoder.QRCodeGenerator.ECCLevel.Q);
                var qrCode = new QRCoder.PngByteQRCode(qrCodeData);
                var qrCodeImage = qrCode.GetGraphic(20);  // 20 pixels per module

                // Create directory if it doesn't exist
                var qrDirectory = Path.Combine(_basePath, DateTime.Now.ToString("yyyy-MM"));
                Directory.CreateDirectory(qrDirectory);

                // Generate unique filename
                var fileName = $"{documentNumber}_{DateTime.Now:yyyyMMddHHmmss}.png";
                var filePath = Path.Combine(qrDirectory, fileName);

                await File.WriteAllBytesAsync(filePath, qrCodeImage);

                _logger.LogInformation("Generated QR code for document {DocumentNumber}: {FilePath}",
                    documentNumber, filePath);

                return filePath;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generating QR code for document {DocumentNumber}",
                    documentNumber);
                throw;
            }
        }

        public async Task<bool> ValidateQRCode(string filePath)
        {
            try
            {
                if (!File.Exists(filePath))
                {
                    _logger.LogWarning("QR code file not found: {FilePath}", filePath);
                    return false;
                }

                var fileInfo = new FileInfo(filePath);
                if (fileInfo.Length == 0)
                {
                    _logger.LogWarning("QR code file is empty: {FilePath}", filePath);
                    return false;
                }

                using var image = Image.FromFile(filePath);
                if (image.Width < 100 || image.Height < 100)
                {
                    _logger.LogWarning("QR code image dimensions too small: {FilePath}", filePath);
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error validating QR code: {FilePath}", filePath);
                return false;
            }
        }

        public async Task CleanupOldQRCodes(int retentionDays)
        {
            try
            {
                var cutoffDate = DateTime.Now.AddDays(-retentionDays);
                var directories = Directory.GetDirectories(_basePath);

                foreach (var directory in directories)
                {
                    var dirInfo = new DirectoryInfo(directory);
                    var files = dirInfo.GetFiles("*.png");

                    foreach (var file in files)
                    {
                        if (file.CreationTime < cutoffDate)
                        {
                            file.Delete();
                            _logger.LogInformation("Deleted old QR code: {FilePath}", file.FullName);
                        }
                    }

                    // Remove empty directories
                    if (!Directory.EnumerateFileSystemEntries(directory).Any())
                    {
                        Directory.Delete(directory);
                        _logger.LogInformation("Removed empty QR code directory: {Directory}", directory);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error cleaning up old QR codes");
                throw;
            }
        }
    }
}