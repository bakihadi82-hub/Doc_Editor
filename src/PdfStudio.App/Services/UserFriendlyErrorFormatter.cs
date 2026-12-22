using System.IO.Packaging;
using DocumentFormat.OpenXml.Packaging;

namespace PdfStudio.App.Services;

public sealed record FormattedError(string Title, string Message, string TechnicalDetails);

/// <summary>
/// Converts raw runtime, I/O, OpenXML, and rendering exceptions into clear,
/// actionable user messages while logging full diagnostic details.
/// </summary>
public static class UserFriendlyErrorFormatter
{
    public static FormattedError Format(Exception ex, string operationContext, string? filePath = null)
    {
        ArgumentNullException.ThrowIfNull(ex);
        CrashLogger.LogException(ex, operationContext);

        string fileName = !string.IsNullOrWhiteSpace(filePath)
            ? Path.GetFileName(filePath)
            : "the selected file";

        string details = ex.ToString();

        return ex switch
        {
            FileNotFoundException or DirectoryNotFoundException => new FormattedError(
                "File Not Found",
                $"Could not find \"{fileName}\". It may have been moved, renamed, or deleted.",
                details),

            UnauthorizedAccessException => new FormattedError(
                "Permission Denied",
                $"You do not have permission to access \"{fileName}\". Check the file permissions or try saving to a different folder.",
                details),

            IOException ioEx when IsSharingViolation(ioEx) => new FormattedError(
                "File Is in Use",
                $"\"{fileName}\" is currently open in another program. Close the other program and try again.",
                details),

            IOException ioEx when IsDiskFull(ioEx) => new FormattedError(
                "Not Enough Disk Space",
                $"There is not enough free disk space to save \"{fileName}\". Free up space or choose another drive.",
                details),

            IOException => new FormattedError(
                "File Access Error",
                $"A disk or file error occurred while working with \"{fileName}\". Please make sure the location is available and try again.",
                details),

            OpenXmlPackageException or FileFormatException or InvalidDataException => new FormattedError(
                "Damaged or Invalid File",
                $"\"{fileName}\" appears to be corrupted or is not a valid file for its extension.",
                details),

            NotSupportedException => new FormattedError(
                "Unsupported File Format",
                $"\"{fileName}\" uses a format or feature that is not currently supported.",
                details),

            _ when ex.Message.Contains("error code 3", StringComparison.OrdinalIgnoreCase) => new FormattedError(
                "Could Not Read PDF",
                $"\"{fileName}\" appears to be damaged or is not a valid PDF document.",
                details),

            _ when ex.Message.Contains("error code 4", StringComparison.OrdinalIgnoreCase) ||
                   ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase) => new FormattedError(
                "Password Required",
                $"\"{fileName}\" is password-protected. Enter the correct password to open it.",
                details),

            _ when ex.Message.Contains("Failed to decode image", StringComparison.OrdinalIgnoreCase) => new FormattedError(
                "Could Not Open Image",
                $"\"{fileName}\" could not be decoded. The image may be corrupted or use an unsupported encoding.",
                details),

            _ => new FormattedError(
                "Unable to Complete Action",
                string.IsNullOrWhiteSpace(filePath)
                    ? "An unexpected error occurred while completing this action. Technical details have been saved to the log."
                    : $"Could not complete the operation on \"{fileName}\". Technical details have been saved to the log.",
                details)
        };
    }

    public static bool IsBinaryFormat(string filePath)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext is ".pdf" or ".docx" or ".odt" or ".epub" or ".doc"
            or ".xlsx" or ".ods" or ".xls" or ".pptx"
            or ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" or ".tiff" or ".tif";
    }

    private static bool IsSharingViolation(IOException ex)
    {
        int code = ex.HResult & 0xFFFF;
        // Windows ERROR_SHARING_VIOLATION (32), ERROR_LOCK_VIOLATION (33)
        return code is 32 or 33 ||
               ex.Message.Contains("being used by another process", StringComparison.OrdinalIgnoreCase) ||
               ex.Message.Contains("sharing violation", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDiskFull(IOException ex)
    {
        int code = ex.HResult & 0xFFFF;
        // Windows ERROR_HANDLE_DISK_FULL (39), ERROR_DISK_FULL (112)
        return code is 39 or 112 ||
               ex.Message.Contains("not enough space", StringComparison.OrdinalIgnoreCase) ||
               ex.Message.Contains("disk full", StringComparison.OrdinalIgnoreCase);
    }
}
