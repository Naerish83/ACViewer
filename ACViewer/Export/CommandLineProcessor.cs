using System;
using System.IO;
using System.Text;

using ACE.DatLoader;

using ACViewer.Config;

namespace ACViewer.Export
{
    public static class CommandLineProcessor
    {
        public static bool TryHandle(string[] args)
        {
            if (args == null || args.Length == 0)
                return false;

            string outputPath = null;
            string filterValue = null;
            string acFolderOverride = null;

            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (string.Equals(arg, "--export-clothingbase", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Missing output folder after --export-clothingbase.");
                        Environment.ExitCode = 1;
                        return true;
                    }

                    outputPath = args[++i];
                }
                else if (string.Equals(arg, "--filter", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Missing filter value after --filter.");
                        Environment.ExitCode = 1;
                        return true;
                    }

                    filterValue = args[++i];
                }
                else if (string.Equals(arg, "--ac-folder", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Missing folder path after --ac-folder.");
                        Environment.ExitCode = 1;
                        return true;
                    }

                    acFolderOverride = args[++i];
                }
            }

            if (outputPath == null)
                return false;

            try
            {
                var filter = ClothingExportFilterExtensions.Parse(filterValue);
                var acFolder = ResolveAcFolder(acFolderOverride);
                InitializeDatManager(acFolder);

                var summary = ClothingBaseExporter.Export(outputPath, filter, Console.WriteLine);
                Console.WriteLine($"Export complete: {summary.ExportedCount} clothing base entries written to {summary.OutputFolder} (skipped {summary.SkippedCount}).");
                Environment.ExitCode = 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Clothing base export failed: {ex.Message}");
                Environment.ExitCode = 1;
            }

            return true;
        }

        private static string ResolveAcFolder(string overridePath)
        {
            if (!string.IsNullOrWhiteSpace(overridePath))
            {
                var fullPath = Path.GetFullPath(overridePath);
                if (!Directory.Exists(fullPath))
                    throw new DirectoryNotFoundException($"AC folder not found: {fullPath}");

                return fullPath;
            }

            ConfigManager.LoadConfig();
            var configPath = ConfigManager.Config?.ACFolder;
            if (string.IsNullOrWhiteSpace(configPath))
                throw new InvalidOperationException("AC folder is not configured. Set ACFolder in ACViewer.json or provide --ac-folder.");

            var resolved = Path.GetFullPath(configPath);
            if (!Directory.Exists(resolved))
                throw new DirectoryNotFoundException($"Configured AC folder does not exist: {resolved}");

            return resolved;
        }

        private static void InitializeDatManager(string acFolder)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            DatManager.Initialize(acFolder, true, true);
        }
    }
}
