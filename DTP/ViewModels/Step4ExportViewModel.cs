using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DTP.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace DTP.ViewModels;

public enum PlaceholderState
{
    Missing,
    Empty,
    Filled
}

public partial class PlaceholderItem : ObservableObject
{
    public string Name { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BackgroundColor))]
    private PlaceholderState _state = PlaceholderState.Missing;

    public string BackgroundColor => State switch
    {
        PlaceholderState.Filled => "#4CAF50",
        PlaceholderState.Empty => "#FF9800",
        _ => "#808080"
    };
}

public partial class TemplateFileItem : ObservableObject
{
    [ObservableProperty] private string _filePath = string.Empty;
    [ObservableProperty] private string _fileName = string.Empty;
    [ObservableProperty] private bool _isGlobal = false;
    [ObservableProperty] private bool _isEnabled = true;

    public ObservableCollection<PlaceholderItem> FoundPlaceholders { get; } = new();
    public HashSet<string> RawPlaceholderTokens { get; } = new();
}

public partial class Step4ExportViewModel : ViewModelBase
{
    [ObservableProperty] private string _exportFolderPath = string.Empty;
    [ObservableProperty] private bool _generateSingleFiles = true;
    [ObservableProperty] private bool _generateCombinedFile = false;

    public ObservableCollection<TemplateFileItem> SelectedTemplates { get; } = new();
    public ObservableCollection<OrderPackage> OrdersToExport { get; set; } = new();

    [ObservableProperty] private bool _isExporting = false;
    [ObservableProperty] private bool _isExportFinished = false;
    [ObservableProperty] private int _exportProgress = 0;
    [ObservableProperty] private string _exportStatusText = "Warte auf Start...";

    public Action? SaveConfigCallback { get; set; }

    public Step4ExportViewModel()
    {
    }

    private static string SanitizeKey(string name) =>
        name.Replace(" ", "_").Replace("-", "_").Replace(".", "_");

    private static string ResolveOrderId(OrderPackage order)
    {
        var meta = order.LocalMetadata.FirstOrDefault(m =>
            (m.Key == "Auftragsnummer" || m.Key == "Auftrag") &&
            !string.IsNullOrWhiteSpace(m.Value));

        return meta != null ? meta.Value : order.OrderName;
    }

    private static void SetOrCombineAvailability(Dictionary<string, bool> dict, string key, bool hasContent)
    {
        if (!dict.ContainsKey(key)) dict[key] = hasContent;
        else dict[key] |= hasContent;
    }

    [RelayCommand]
    private async Task SelectExportFolderAsync()
    {
        var desktop = Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        if (desktop?.MainWindow == null) return;

        var folder = await desktop.MainWindow.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Ziel-Ordner für den Export auswählen"
        });

        if (folder.Count > 0)
        {
            ExportFolderPath = folder[0].Path.LocalPath;
            SystemLogger.Add($"Export-Zielordner gesetzt auf: {ExportFolderPath}");
        }
    }

    [RelayCommand]
    private async Task AddTemplatesAsync()
    {
        var desktop = Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        if (desktop?.MainWindow == null) return;

        var files = await desktop.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Word / Excel Vorlagen auswählen",
            AllowMultiple = true,
            FileTypeFilter = new[] { new FilePickerFileType("Office Dateien") { Patterns = new[] { "*.docx", "*.xlsx" } } }
        });

        if (files.Count > 0)
        {
            ProcessTemplateFiles(files);
        }
    }

    public void ProcessTemplateFiles(IEnumerable<IStorageFile> files)
    {
        foreach (var file in files)
        {
            if (SelectedTemplates.Any(x => x.FilePath == file.Path.LocalPath)) continue;

            var item = new TemplateFileItem
            {
                FilePath = file.Path.LocalPath,
                FileName = file.Name
            };

            ExtractPlaceholders(item);
            SelectedTemplates.Add(item);

            SystemLogger.Add($"Vorlage hinzugefügt: {file.Name} ({item.FoundPlaceholders.Count} Platzhalter gefunden)");
        }

        UpdatePlaceholderStatus();
    }

    public void UpdatePlaceholderStatus()
    {
        var normalKeys = new Dictionary<string, bool>();
        var globalKeys = new Dictionary<string, bool>();

        globalKeys["Gesamt_Auftraege"] = OrdersToExport.Count > 0;
        globalKeys["Datum"] = true;

        var typeCounts = new Dictionary<string, int>();

        int orderIndex = 1;
        foreach (var order in OrdersToExport)
        {
            foreach (var meta in order.LocalMetadata)
            {
                bool hasContent = !string.IsNullOrWhiteSpace(meta.Value);
                SetOrCombineAvailability(normalKeys, meta.Key, hasContent);
                globalKeys[$"Auftrag_{orderIndex}_{meta.Key}"] = hasContent;
            }

            string rawOrderId = ResolveOrderId(order);
            globalKeys[$"Auftrag_{orderIndex}"] = !string.IsNullOrWhiteSpace(rawOrderId);

            foreach (var part in order.AssignedParts)
            {
                string safeKey = SanitizeKey(part.PartName);
                var first = part.SerialNumbers.FirstOrDefault();

                SetOrCombineAvailability(normalKeys, safeKey, first != null && !first.IsMissing && !string.IsNullOrWhiteSpace(first.SerialNumber));
                SetOrCombineAvailability(normalKeys, $"{safeKey}_Nr2", first != null && !first.IsMissing && !string.IsNullOrWhiteSpace(first.SecondNumber));
                SetOrCombineAvailability(normalKeys, $"{safeKey}_Nr3", first != null && !first.IsMissing && !string.IsNullOrWhiteSpace(first.ThirdNumber));

                if (!typeCounts.ContainsKey(safeKey)) typeCounts[safeKey] = 0;
                typeCounts[safeKey] += part.SerialNumbers.Count(x => !x.IsMissing);

                for (int i = 0; i < part.SerialNumbers.Count; i++)
                {
                    var entry = part.SerialNumbers[i];
                    bool hasSn = !entry.IsMissing && !string.IsNullOrWhiteSpace(entry.SerialNumber);
                    bool hasNr2 = !entry.IsMissing && !string.IsNullOrWhiteSpace(entry.SecondNumber);
                    bool hasNr3 = !entry.IsMissing && !string.IsNullOrWhiteSpace(entry.ThirdNumber);

                    SetOrCombineAvailability(normalKeys, $"{safeKey}_{i + 1}", hasSn);
                    SetOrCombineAvailability(normalKeys, $"{safeKey}_Nr2_{i + 1}", hasNr2);
                    SetOrCombineAvailability(normalKeys, $"{safeKey}_Nr3_{i + 1}", hasNr3);

                    globalKeys[$"{safeKey}_{i + 1}_{orderIndex}"] = hasSn;
                    globalKeys[$"{safeKey}_Nr2_{i + 1}_{orderIndex}"] = hasNr2;
                    globalKeys[$"{safeKey}_Nr3_{i + 1}_{orderIndex}"] = hasNr3;
                }
            }
            orderIndex++;
        }

        foreach (var kvp in typeCounts)
        {
            globalKeys[$"Summe_{kvp.Key}"] = kvp.Value > 0;
        }

        foreach (var k in globalKeys.Keys.ToList()) globalKeys[$" {k} "] = globalKeys[k];
        foreach (var k in normalKeys.Keys.ToList()) normalKeys[$" {k} "] = normalKeys[k];

        foreach (var template in SelectedTemplates)
        {
            var targetDictionary = template.IsGlobal ? globalKeys : normalKeys;

            foreach (var ph in template.FoundPlaceholders)
            {
                if (targetDictionary.TryGetValue(ph.Name, out bool hasContent))
                {
                    ph.State = hasContent ? PlaceholderState.Filled : PlaceholderState.Empty;
                }
                else
                {
                    ph.State = PlaceholderState.Missing;
                }
            }
        }
    }

    [RelayCommand]
    private void RefreshPlaceholderStatus() => UpdatePlaceholderStatus();

    [RelayCommand]
    private void RemoveTemplate(TemplateFileItem item)
    {
        if (item != null) SelectedTemplates.Remove(item);
    }

    private void ExtractPlaceholders(TemplateFileItem item)
    {
        try
        {
            using var fileStream = new FileStream(item.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var archive = new ZipArchive(fileStream, ZipArchiveMode.Read);

            var targetEntries = archive.Entries.Where(e =>
                e.FullName == "word/document.xml" ||
                (e.FullName.StartsWith("word/header") && e.FullName.EndsWith(".xml")) ||
                (e.FullName.StartsWith("word/footer") && e.FullName.EndsWith(".xml")) ||
                e.FullName == "xl/sharedStrings.xml");

            var found = new HashSet<string>();
            foreach (var entry in targetEntries)
            {
                using var stream = entry.Open();
                using var reader = new StreamReader(stream);
                var xml = reader.ReadToEnd();

                var plainText = Regex.Replace(xml, "<.*?>", string.Empty);
                var matches = Regex.Matches(plainText, @"\{\{(.*?)\}\}");

                foreach (Match m in matches)
                {
                    string rawInner = m.Groups[1].Value;
                    if (!string.IsNullOrWhiteSpace(rawInner))
                    {
                        item.RawPlaceholderTokens.Add(rawInner);
                    }

                    string ph = rawInner.Trim();
                    if (!string.IsNullOrWhiteSpace(ph) && found.Add(ph))
                    {
                        item.FoundPlaceholders.Add(new PlaceholderItem { Name = ph });
                    }
                }
            }
        }
        catch { }
    }

    [RelayCommand]
    private void OpenFolder()
    {
        if (!string.IsNullOrWhiteSpace(ExportFolderPath) && Directory.Exists(ExportFolderPath))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = ExportFolderPath,
                UseShellExecute = true,
                Verb = "open"
            });
        }
    }

    [RelayCommand]
    private async Task StartExportAsync()
    {
        var activeTemplates = SelectedTemplates.Where(t => t.IsEnabled).ToList();
        if (activeTemplates.Count == 0 || string.IsNullOrWhiteSpace(ExportFolderPath) || OrdersToExport.Count == 0) return;

        SaveConfigCallback?.Invoke();

        IsExporting = true;
        IsExportFinished = false;
        ExportProgress = 0;

        bool actualGenerateSingleFiles = GenerateSingleFiles || !GenerateCombinedFile;

        SystemLogger.Add($"Export gestartet ({activeTemplates.Count}/{SelectedTemplates.Count} aktive Vorlagen). Einzeldokumente: {actualGenerateSingleFiles}, Combined: {GenerateCombinedFile}");

        await Task.Run(() =>
        {
            try
            {
                var normalTemplates = activeTemplates.Where(t => !t.IsGlobal).ToList();
                var globalTemplates = activeTemplates.Where(t => t.IsGlobal).ToList();

                int totalTasks = (OrdersToExport.Count * normalTemplates.Count) + globalTemplates.Count;
                if (totalTasks == 0) totalTasks = 1;
                int currentTask = 0;

                var allRawTokens = new HashSet<string>(activeTemplates.SelectMany(t => t.RawPlaceholderTokens));

                var generatedFilesMap = new Dictionary<TemplateFileItem, List<string>>();
                foreach (var t in activeTemplates) generatedFilesMap[t] = new List<string>();

                string tempDir = Path.Combine(Path.GetTempPath(), "DTP_TempFiles_" + Guid.NewGuid());
                Directory.CreateDirectory(tempDir);

                var safeTemplatePaths = new Dictionary<TemplateFileItem, string>();
                foreach (var template in activeTemplates)
                {
                    string tempPath = Path.Combine(tempDir, "TMP_" + template.FileName);
                    CopyFileSafe(template.FilePath, tempPath);
                    safeTemplatePaths[template] = tempPath;
                }

                var allRequestedPlaceholders = new HashSet<string>(activeTemplates.SelectMany(t => t.FoundPlaceholders.Select(p => p.Name)));

                // ==========================================
                // 1. GLOBALER KONTEXT
                // ==========================================
                var globalContext = new Dictionary<string, object>
                {
                    ["Gesamt_Auftraege"] = OrdersToExport.Count,
                    ["Datum"] = DateTime.Now.ToString("dd.MM.yyyy")
                };

                var typeCounts = new Dictionary<string, int>();

                int orderIndexForGlobal = 1;
                foreach (var order in OrdersToExport)
                {
                    globalContext[$"Auftrag_{orderIndexForGlobal}"] = ResolveOrderId(order);

                    foreach (var meta in order.LocalMetadata)
                    {
                        globalContext[$"Auftrag_{orderIndexForGlobal}_{meta.Key}"] = meta.Value;
                    }

                    foreach (var part in order.AssignedParts)
                    {
                        string safeKey = SanitizeKey(part.PartName);

                        if (!typeCounts.ContainsKey(safeKey)) typeCounts[safeKey] = 0;
                        typeCounts[safeKey] += part.SerialNumbers.Count(x => !x.IsMissing);

                        for (int i = 0; i < part.SerialNumbers.Count; i++)
                        {
                            var entry = part.SerialNumbers[i];
                            globalContext[$"{safeKey}_{i + 1}_{orderIndexForGlobal}"] = entry.SerialNumber;
                            globalContext[$"{safeKey}_Nr2_{i + 1}_{orderIndexForGlobal}"] = entry.SecondNumber;
                            globalContext[$"{safeKey}_Nr3_{i + 1}_{orderIndexForGlobal}"] = entry.ThirdNumber;
                        }
                    }
                    orderIndexForGlobal++;
                }

                foreach (var kvp in typeCounts)
                {
                    globalContext[$"Summe_{kvp.Key}"] = kvp.Value;
                }

                foreach (var k in globalContext.Keys.ToList())
                {
                    globalContext[$" {k} "] = globalContext[k];
                }

                // ==========================================
                // 2. NORMALE DOKUMENTE (PRO AUFTRAG)
                // ==========================================
                foreach (var order in OrdersToExport)
                {
                    var context = new Dictionary<string, object>();
                    foreach (var meta in order.LocalMetadata) context[meta.Key] = meta.Value;

                    foreach (var part in order.AssignedParts)
                    {
                        string safeKey = SanitizeKey(part.PartName);
                        var first = part.SerialNumbers.FirstOrDefault();

                        context[safeKey] = first?.SerialNumber ?? "";
                        context[$"{safeKey}_Nr2"] = first?.SecondNumber ?? "";
                        context[$"{safeKey}_Nr3"] = first?.ThirdNumber ?? "";

                        for (int i = 0; i < part.SerialNumbers.Count; i++)
                        {
                            var entry = part.SerialNumbers[i];
                            context[$"{safeKey}_{i + 1}"] = entry.SerialNumber;
                            context[$"{safeKey}_Nr2_{i + 1}"] = entry.SecondNumber;
                            context[$"{safeKey}_Nr3_{i + 1}"] = entry.ThirdNumber;
                        }
                    }

                    foreach (var k in context.Keys.ToList())
                    {
                        context[$" {k} "] = context[k];
                    }

                    foreach (var ph in allRequestedPlaceholders)
                    {
                        if (!context.ContainsKey(ph)) context[ph] = "";
                        if (!context.ContainsKey($" {ph} ")) context[$" {ph} "] = "";
                    }

                    foreach (var rawToken in allRawTokens)
                    {
                        string trimmed = rawToken.Trim();
                        context[rawToken] = context.TryGetValue(trimmed, out var val) ? val : "";
                    }

                    string rawOrderId = ResolveOrderId(order);
                    string safeOrderId = string.Join("_", rawOrderId.Split(Path.GetInvalidFileNameChars()));

                    foreach (var template in normalTemplates)
                    {
                        string rawTName = Path.GetFileNameWithoutExtension(template.FileName);
                        string safeTName = string.Join("_", rawTName.Split(Path.GetInvalidFileNameChars()));
                        string ext = Path.GetExtension(template.FileName).ToLower();

                        Dispatcher.UIThread.Post(() => ExportStatusText = $"Generiere: {safeTName} ({safeOrderId})...");

                        bool isExcel = (ext == ".xlsx");
                        string saveDir = (actualGenerateSingleFiles || isExcel) ? ExportFolderPath : tempDir;

                        string dateString = DateTime.Now.ToString("yyyyMMdd");
                        string baseName = $"{safeTName}_Einzel_{dateString}_Auftrag-{safeOrderId}";
                        string savePath = Path.Combine(saveDir, baseName + ext);

                        int counter = 1;
                        while (File.Exists(savePath) && IsFileLocked(savePath))
                        {
                            savePath = Path.Combine(saveDir, $"{baseName}_{counter}{ext}");
                            counter++;
                        }

                        if (ext == ".docx")
                        {
                            MiniSoftware.MiniWord.SaveAsByTemplate(savePath, safeTemplatePaths[template], context);
                            generatedFilesMap[template].Add(savePath);
                        }
                        else if (ext == ".xlsx")
                        {
                            MiniExcelLibs.MiniExcel.SaveAsByTemplate(savePath, safeTemplatePaths[template], context);
                            generatedFilesMap[template].Add(savePath);
                        }

                        currentTask++;
                        Dispatcher.UIThread.Post(() => ExportProgress = (int)(((double)currentTask / totalTasks) * 100));
                        SystemLogger.Add($"Generiert: {Path.GetFileName(savePath)}");
                    }
                }

                // ==========================================
                // 3. GLOBALE DOKUMENTE
                // ==========================================
                foreach (var ph in allRequestedPlaceholders)
                {
                    if (!globalContext.ContainsKey(ph)) globalContext[ph] = "";
                    if (!globalContext.ContainsKey($" {ph} ")) globalContext[$" {ph} "] = "";
                }

                foreach (var rawToken in allRawTokens)
                {
                    string trimmed = rawToken.Trim();
                    globalContext[rawToken] = globalContext.TryGetValue(trimmed, out var val) ? val : "";
                }

                foreach (var template in globalTemplates)
                {
                    string rawTName = Path.GetFileNameWithoutExtension(template.FileName);
                    string safeTName = string.Join("_", rawTName.Split(Path.GetInvalidFileNameChars()));
                    string ext = Path.GetExtension(template.FileName).ToLower();

                    Dispatcher.UIThread.Post(() => ExportStatusText = $"Generiere globales Dokument: {safeTName}...");

                    bool isExcel = (ext == ".xlsx");
                    string saveDir = (actualGenerateSingleFiles || isExcel) ? ExportFolderPath : tempDir;

                    string dateString = DateTime.Now.ToString("yyyyMMdd");
                    string baseName = $"{safeTName}_GLOBAL_{dateString}";
                    string savePath = Path.Combine(saveDir, baseName + ext);

                    int counter = 1;
                    while (File.Exists(savePath) && IsFileLocked(savePath))
                    {
                        savePath = Path.Combine(saveDir, $"{baseName}_{counter}{ext}");
                        counter++;
                    }

                    if (ext == ".docx")
                    {
                        MiniSoftware.MiniWord.SaveAsByTemplate(savePath, safeTemplatePaths[template], globalContext);
                        generatedFilesMap[template].Add(savePath);
                    }
                    else if (ext == ".xlsx")
                    {
                        MiniExcelLibs.MiniExcel.SaveAsByTemplate(savePath, safeTemplatePaths[template], globalContext);
                        generatedFilesMap[template].Add(savePath);
                    }

                    currentTask++;
                    Dispatcher.UIThread.Post(() => ExportProgress = (int)(((double)currentTask / totalTasks) * 100));
                    SystemLogger.Add($"Global generiert: {Path.GetFileName(savePath)}");
                }

                // ==========================================
                // 4. MASTER-DOKUMENT (COMBINED)
                // ==========================================
                if (GenerateCombinedFile)
                {
                    Dispatcher.UIThread.Post(() => ExportStatusText = "Starte Word-Schnittstelle für den Merge...");
                    Type? wordType = Type.GetTypeFromProgID("Word.Application");
                    if (wordType != null)
                    {
                        dynamic wordApp = Activator.CreateInstance(wordType)!;
                        wordApp.Visible = false;

                        try
                        {
                            foreach (var kvp in generatedFilesMap)
                            {
                                var template = kvp.Key;
                                var files = kvp.Value;

                                if (files.Count > 0 && template.FileName.ToLower().EndsWith(".docx"))
                                {
                                    string rawTName = Path.GetFileNameWithoutExtension(template.FileName);
                                    string safeTName = string.Join("_", rawTName.Split(Path.GetInvalidFileNameChars()));

                                    Dispatcher.UIThread.Post(() => ExportStatusText = $"Führe Dokumente für {safeTName} zusammen...");
                                    SystemLogger.Add($"Führe Dokumente für {safeTName} zusammen...");

                                    dynamic masterDoc = wordApp.Documents.Open(files[0]);
                                    dynamic selection = wordApp.Selection;

                                    for (int i = 1; i < files.Count; i++)
                                    {
                                        selection.EndKey(6);
                                        selection.InsertBreak(7);
                                        selection.InsertFile(files[i]);
                                    }

                                    string masterDate = DateTime.Now.ToString("yyyyMMdd");
                                    string scopeTag = template.IsGlobal ? "GLOBAL_Gesamt" : "Gesamt";
                                    string baseMasterName = $"{safeTName}_{scopeTag}_{masterDate}";

                                    string masterPath = Path.Combine(ExportFolderPath, baseMasterName + ".docx");
                                    int masterCounter = 1;
                                    while (File.Exists(masterPath) && IsFileLocked(masterPath))
                                    {
                                        masterPath = Path.Combine(ExportFolderPath, $"{baseMasterName}_{masterCounter}.docx");
                                        masterCounter++;
                                    }

                                    masterDoc.SaveAs2(masterPath);
                                    masterDoc.Close();

                                    SystemLogger.Add($"Masterdokument erstellt: {Path.GetFileName(masterPath)}");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            SystemLogger.Add("Fehler beim Word Merge: " + ex.Message);
                        }
                        finally
                        {
                            wordApp.Quit();
                            System.Runtime.InteropServices.Marshal.ReleaseComObject(wordApp);
                        }
                    }
                }

                if (Directory.Exists(tempDir))
                {
                    try { Directory.Delete(tempDir, true); } catch { }
                }

                SystemLogger.Add("Export vollständig und fehlerfrei abgeschlossen!");

                Dispatcher.UIThread.Post(() =>
                {
                    ExportStatusText = "Export erfolgreich abgeschlossen!";
                    IsExportFinished = true;
                });
            }
            catch (Exception ex)
            {
                SystemLogger.Add($"Schwerer Fehler beim Export Prozess: {ex.Message}");
                Dispatcher.UIThread.Post(() => ExportStatusText = "FEHLER beim Export!");
            }
        });
    }

    [RelayCommand]
    private void ResetExport()
    {
        IsExporting = false;
        IsExportFinished = false;
        ExportProgress = 0;
    }

    private static void CopyFileSafe(string sourcePath, string destinationPath)
    {
        using var sourceStream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var destStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
        sourceStream.CopyTo(destStream);
    }

    private bool IsFileLocked(string filePath)
    {
        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.None);
            stream.Close();
        }
        catch (IOException)
        {
            return true;
        }
        return false;
    }
}