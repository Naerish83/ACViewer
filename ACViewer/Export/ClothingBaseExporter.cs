using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;

using Newtonsoft.Json;

namespace ACViewer.Export
{
    public static class ClothingBaseExporter
    {
        private static readonly JsonSerializerSettings SerializerSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore
        };

        public static ClothingExportSummary Export(string outputFolder, ClothingExportFilter filter, Action<string> logger = null)
        {
            if (DatManager.PortalDat == null)
                throw new InvalidOperationException("Portal DAT must be loaded before exporting clothing base data.");

            if (string.IsNullOrWhiteSpace(outputFolder))
                throw new ArgumentException("Output folder must be provided", nameof(outputFolder));

            var resolvedOutput = Path.GetFullPath(outputFolder);
            Directory.CreateDirectory(resolvedOutput);

            var manifestEntries = new List<ClothingManifestEntry>();
            var exportedCount = 0;
            var skippedCount = 0;

            var clothingIds = DatManager.PortalDat.AllFiles.Keys
                .Where(id => (id >> 24) == 0x10)
                .OrderBy(id => id)
                .ToList();

            foreach (var clothingId in clothingIds)
            {
                var clothing = DatManager.PortalDat.ReadFromDat<ClothingTable>(clothingId);
                if (clothing == null)
                {
                    skippedCount++;
                    logger?.Invoke($"Skipping {clothingId} - failed to load clothing table.");
                    continue;
                }

                var exportEntry = BuildExport(clothing, logger);

                if (exportEntry.Kind == ClothingExportType.None)
                {
                    skippedCount++;
                    logger?.Invoke($"Skipping {exportEntry.ClothingBase} - no palette or texture swaps detected.");
                    continue;
                }

                if (!filter.Includes(exportEntry.Kind))
                {
                    skippedCount++;
                    logger?.Invoke($"Skipping {exportEntry.ClothingBase} - filtered out as {exportEntry.Type}.");
                    continue;
                }

                var filename = Path.Combine(resolvedOutput, $"CB_{exportEntry.ClothingBase}.json");
                File.WriteAllText(filename, JsonConvert.SerializeObject(exportEntry, SerializerSettings));

                manifestEntries.Add(new ClothingManifestEntry
                {
                    Id = exportEntry.ClothingBase,
                    Type = exportEntry.Type,
                    Name = exportEntry.FriendlyName
                });

                exportedCount++;
            }

            var manifestPath = Path.Combine(resolvedOutput, "manifest.json");
            File.WriteAllText(manifestPath, JsonConvert.SerializeObject(manifestEntries, SerializerSettings));

            return new ClothingExportSummary(exportedCount, skippedCount, resolvedOutput);
        }

        private static ClothingBaseExport BuildExport(ClothingTable clothing, Action<string> logger)
        {
            var modelEntries = new List<ModelTextureExport>();
            var aggregatedTextureSwaps = new Dictionary<(uint OldTexture, uint NewTexture), TextureSwapExport>();
            var hasTextureSwap = false;

            if (clothing.ClothingBaseEffects != null)
            {
                foreach (var baseEffectEntry in clothing.ClothingBaseEffects)
                {
                    var setupId = baseEffectEntry.Key;
                    var baseEffect = baseEffectEntry.Value;
                    if (baseEffect?.CloObjectEffects == null) continue;

                    foreach (var objectEffect in baseEffect.CloObjectEffects)
                    {
                        if (objectEffect == null) continue;

                        var textureSwaps = objectEffect.CloTextureEffects?
                            .Where(t => t != null && (t.OldTexture != 0 || t.NewTexture != 0))
                            .Select(t => new TextureSwapExport
                            {
                                OldTexture = t.OldTexture,
                                NewTexture = t.NewTexture
                            })
                            .ToList();

                        if (textureSwaps == null || textureSwaps.Count == 0) continue;

                        hasTextureSwap = true;

                        modelEntries.Add(new ModelTextureExport
                        {
                            SetupId = setupId,
                            PartIndex = objectEffect.Index,
                            ModelId = objectEffect.ModelId,
                            TextureSwaps = textureSwaps
                        });

                        foreach (var swap in textureSwaps)
                        {
                            var key = (swap.OldTexture, swap.NewTexture);
                            if (!aggregatedTextureSwaps.ContainsKey(key))
                            {
                                aggregatedTextureSwaps[key] = new TextureSwapExport
                                {
                                    OldTexture = swap.OldTexture,
                                    NewTexture = swap.NewTexture
                                };
                            }
                        }
                    }
                }
            }

            var paletteTemplates = new List<PaletteTemplateExport>();
            var hasPaletteSwap = false;

            if (clothing.ClothingSubPalEffects != null)
            {
                foreach (var paletteEntry in clothing.ClothingSubPalEffects)
                {
                    var templateId = paletteEntry.Key;
                    var effect = paletteEntry.Value;
                    if (effect == null) continue;

                    if (effect.CloSubPalettes == null || effect.CloSubPalettes.Count == 0)
                    {
                        logger?.Invoke($"Skipping palette template {templateId} for {clothing.Id} - no sub-palettes defined.");
                        continue;
                    }

                    var slot = DeterminePaletteSlot(effect, templateId);

                    foreach (var subPalette in effect.CloSubPalettes)
                    {
                        if (subPalette == null)
                            continue;

                        if (subPalette.PaletteSet == 0)
                        {
                            logger?.Invoke($"Skipping palette entry for {clothing.Id} template {templateId} - missing PaletteSet.");
                            continue;
                        }

                        var ranges = subPalette.Ranges?
                            .Select(r => new PaletteRangeExport
                            {
                                Offset = r.Offset,
                                NumColors = r.NumColors
                            })
                            .ToList();

                        if (ranges == null || ranges.Count == 0)
                        {
                            logger?.Invoke($"Skipping palette entry for {clothing.Id} template {templateId} - no ranges defined.");
                            continue;
                        }

                        hasPaletteSwap = true;

                        paletteTemplates.Add(new PaletteTemplateExport
                        {
                            Slot = slot,
                            Template = templateId,
                            PaletteSet = subPalette.PaletteSet,
                            Ranges = ranges
                        });
                    }
                }
            }

            var kind = DetermineKind(hasPaletteSwap, hasTextureSwap);
            var friendlyName = BuildFriendlyName(clothing);

            var exportEntry = new ClothingBaseExport
            {
                Kind = kind,
                ClothingBase = clothing.Id,
                FriendlyName = friendlyName,
                Type = kind.ToString(),
                Models = modelEntries.Count > 0 ? modelEntries : null,
                PaletteTemplates = paletteTemplates.Count > 0 ? paletteTemplates : null
            };

            if (modelEntries.Count > 0)
            {
                var modelIds = modelEntries
                    .Where(m => m.ModelId != 0)
                    .Select(m => m.ModelId)
                    .Distinct()
                    .ToList();

                if (modelIds.Count == 1)
                    exportEntry.ModelId = modelIds[0];
            }

            if (aggregatedTextureSwaps.Count == 1)
            {
                exportEntry.TextureMap = aggregatedTextureSwaps.Values.First();
            }
            else if (aggregatedTextureSwaps.Count > 1)
            {
                exportEntry.TextureSwaps = aggregatedTextureSwaps.Values.ToList();
            }

            return exportEntry;
        }

        private static uint DeterminePaletteSlot(CloSubPalEffect effect, uint defaultSlot)
        {
            var effectType = effect.GetType();
            var slotProperty = effectType.GetProperty("Slot", BindingFlags.Public | BindingFlags.Instance) ??
                               effectType.GetProperty("PaletteTemplate", BindingFlags.Public | BindingFlags.Instance) ??
                               effectType.GetProperty("SlotId", BindingFlags.Public | BindingFlags.Instance);

            if (slotProperty != null)
            {
                var value = slotProperty.GetValue(effect);
                if (value is uint u)
                    return u;
                if (value is int i && i >= 0)
                    return (uint)i;
            }

            return defaultSlot;
        }

        private static ClothingExportType DetermineKind(bool hasPalette, bool hasTexture)
        {
            if (hasPalette && hasTexture)
                return ClothingExportType.Mixed;
            if (hasPalette)
                return ClothingExportType.PaletteSwap;
            if (hasTexture)
                return ClothingExportType.TextureSwap;
            return ClothingExportType.None;
        }

        private static string BuildFriendlyName(ClothingTable clothing)
        {
            var clothingType = clothing.GetType();
            var nameProperty = clothingType.GetProperty("Name", BindingFlags.Public | BindingFlags.Instance);
            if (nameProperty != null)
            {
                var value = nameProperty.GetValue(clothing) as string;
                if (!string.IsNullOrWhiteSpace(value))
                    return value;
            }

            var portalDat = DatManager.PortalDat;
            if (portalDat != null)
            {
                var friendlyNameMethod = portalDat.GetType().GetMethod("GetFriendlyName", new[] { typeof(uint) });
                if (friendlyNameMethod != null)
                {
                    var friendly = friendlyNameMethod.Invoke(portalDat, new object[] { clothing.Id }) as string;
                    if (!string.IsNullOrWhiteSpace(friendly))
                        return friendly;
                }
            }

            return $"CB-{clothing.Id}";
        }
    }

    public enum ClothingExportType
    {
        None = 0,
        PaletteSwap,
        TextureSwap,
        Mixed
    }

    [Flags]
    public enum ClothingExportFilter
    {
        None = 0,
        Palette = 1 << 0,
        Texture = 1 << 1,
        Mixed = 1 << 2,
        All = Palette | Texture | Mixed
    }

    public static class ClothingExportFilterExtensions
    {
        public static ClothingExportFilter Parse(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return ClothingExportFilter.All;

            var filter = ClothingExportFilter.None;
            var tokens = value.Split(new[] { ',', '|', ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in tokens)
            {
                switch (token.Trim().ToLowerInvariant())
                {
                    case "palette":
                    case "palettes":
                        filter |= ClothingExportFilter.Palette;
                        break;
                    case "texture":
                    case "textures":
                        filter |= ClothingExportFilter.Texture;
                        break;
                    case "mixed":
                        filter |= ClothingExportFilter.Mixed;
                        break;
                    case "all":
                        filter |= ClothingExportFilter.All;
                        break;
                    default:
                        throw new ArgumentException($"Unknown filter value '{token}'. Expected palette, texture, mixed, or all.");
                }
            }

            return filter == ClothingExportFilter.None ? ClothingExportFilter.All : filter;
        }

        public static bool Includes(this ClothingExportFilter filter, ClothingExportType type)
        {
            if (type == ClothingExportType.None)
                return false;

            if (filter.HasFlag(ClothingExportFilter.All))
                return true;

            return type switch
            {
                ClothingExportType.PaletteSwap => filter.HasFlag(ClothingExportFilter.Palette),
                ClothingExportType.TextureSwap => filter.HasFlag(ClothingExportFilter.Texture),
                ClothingExportType.Mixed => filter.HasFlag(ClothingExportFilter.Mixed),
                _ => false
            };
        }
    }

    public class ClothingBaseExport
    {
        [JsonIgnore]
        public ClothingExportType Kind { get; set; }

        public uint ClothingBase { get; set; }
        public string FriendlyName { get; set; }
        public string Type { get; set; }

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public uint? ModelId { get; set; }

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public TextureSwapExport TextureMap { get; set; }

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<TextureSwapExport> TextureSwaps { get; set; }

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<ModelTextureExport> Models { get; set; }

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<PaletteTemplateExport> PaletteTemplates { get; set; }
    }

    public class ModelTextureExport
    {
        public uint SetupId { get; set; }
        public int PartIndex { get; set; }
        public uint ModelId { get; set; }

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<TextureSwapExport> TextureSwaps { get; set; }
    }

    public class TextureSwapExport
    {
        public uint OldTexture { get; set; }
        public uint NewTexture { get; set; }
    }

    public class PaletteTemplateExport
    {
        public uint Slot { get; set; }
        public uint Template { get; set; }
        public uint PaletteSet { get; set; }
        public List<PaletteRangeExport> Ranges { get; set; }
    }

    public class PaletteRangeExport
    {
        public int Offset { get; set; }
        public int NumColors { get; set; }
    }

    public class ClothingManifestEntry
    {
        [JsonProperty("id")]
        public uint Id { get; set; }

        [JsonProperty("type")]
        public string Type { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }
    }

    public class ClothingExportSummary
    {
        public ClothingExportSummary(int exportedCount, int skippedCount, string outputFolder)
        {
            ExportedCount = exportedCount;
            SkippedCount = skippedCount;
            OutputFolder = outputFolder;
        }

        public int ExportedCount { get; }
        public int SkippedCount { get; }
        public string OutputFolder { get; }
    }
}
