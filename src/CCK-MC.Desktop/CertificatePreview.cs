using System.Security.Cryptography;
using Microsoft.Web.WebView2.WinForms;

namespace CckMc.Desktop;

// Development-only local document mirror. The database retains the original attachment.
internal static class LocalCertificateFiles
{
    internal static string Save(string dataDirectory, string assetId, string source)
    =>SaveBytes(dataDirectory,assetId,Path.GetFileName(source),File.ReadAllBytes(source));
    internal static string SaveBytes(string dataDirectory,string assetId,string filename,byte[] bytes)
    {
        var safeId = new string(assetId.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
        if (string.IsNullOrWhiteSpace(safeId)) throw new InvalidDataException("Neplatné ID meradla.");
        var root = Path.GetFullPath(Path.Combine(dataDirectory, "Dokumenty", "Meradla"));
        var folder = Path.Combine(root, safeId);
        Directory.CreateDirectory(folder);
        var file = Path.GetFileName(filename);
        var hash = Convert.ToHexString(SHA256.HashData(bytes))[..12];
        var target = Path.Combine(folder, hash + "_" + file);
        if (!File.Exists(target)) File.WriteAllBytes(target,bytes);
        return target;
    }
}

internal static class CertificatePreview
{
    internal static async Task ShowAsync(IWin32Window owner, string filename, byte[] bytes)
    {
        if (!bytes.AsSpan().StartsWith("%PDF-"u8)) throw new InvalidDataException("Neplatný PDF súbor.");
        // Isolated temporary copy for the embedded PDF renderer; deleted after closing.
        var folder = Path.Combine(Path.GetTempPath(), "VCK-METROLOGY CENTER-preview-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "preview.pdf");
        try
        {
            await File.WriteAllBytesAsync(path, bytes);
            using var dialog = new Form {
                Text = "Náhľad certifikátu – " + filename,
                StartPosition = FormStartPosition.CenterParent,
                Width = 1000, Height = 750, MinimumSize = new Size(550, 400)
            };
            using var viewer = new WebView2 { Dock = DockStyle.Fill };
            dialog.Controls.Add(viewer);
            dialog.Shown += async (_, _) => {
                try {
                    await viewer.EnsureCoreWebView2Async();
                    viewer.CoreWebView2.Settings.AreDevToolsEnabled = false;
                    viewer.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                    viewer.Source = new Uri(path);
                } catch (Exception ex) {
                    UiLanguage.Message(dialog, "PDF náhľad nie je dostupný: " + ex.Message, "VCK-METROLOGY CENTER", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    dialog.Close();
                }
            };
            dialog.ShowDialog(owner);
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { /* OS may still hold the PDF briefly. */ }
        }
    }
}
