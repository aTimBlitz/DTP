using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DocumentFormat.OpenXml.Wordprocessing;
using DTP.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DTP.ViewModels;

public partial class RawDataRow : ObservableObject
{
    [ObservableProperty] private string _teilebezeichnung = string.Empty;
    [ObservableProperty] private string _seriennummer = string.Empty;
    [ObservableProperty] private string _secondNumber = string.Empty;
    [ObservableProperty] private string _thirdNumber = string.Empty;
}

public partial class PreviewRow : ObservableObject
{
    [ObservableProperty] private bool _isIncluded = true;
    public string[] RawData { get; }

    public PreviewRow(string[] raw)
    {
        RawData = raw;
    }

    public string this[int index] => index >= 0 && index < RawData.Length ? RawData[index] : "";
}

public class ImportPatternConfig
{
    public bool HasSavedPattern { get; set; } = false;
    public bool AutoApplySavedPattern { get; set; } = false;
    public int ExpectedColumnCount { get; set; } = 0;

    // Parser-Regeln
    public int SelectedDelimiterIndex { get; set; } = 0; // 0=Auto, 1=Komma, 2=Semikolon, 3=Tab, 4=Leerzeichen, 5=Benutzerdefiniert
    public string CustomDelimiter { get; set; } = "|";
    public bool RespectQuotes { get; set; } = true;
    public bool FirstRowIsHeader { get; set; } = true;
    public bool TrimWhitespace { get; set; } = true;
    public bool RemoveQuotesAfterParse { get; set; } = true;
    public string StripCharacters { get; set; } = string.Empty;


    public int SavedBezIndex { get; set; } = 0;
    public int SavedSnIndex { get; set; } = 1;
    public int SavedNr2OptionIndex { get; set; } = 0;
    public int SavedNr3OptionIndex { get; set; } = 0;
}

public partial class Step1ImportViewModel : ViewModelBase
{
    private bool _isLoadingConfig = false;
    private bool _isReimportMode = false;
    private bool _isLastFileExcel = false;
    private List<string> _lastRawLines = new();
    private List<string[]> _lastExcelRows = new();
    private List<string[]> _rawRecordsCache = new();
    private List<RawDataRow> _lastImportedBatch = new();

    public Action? SaveConfigCallback { get; set; }

    public ObservableCollection<RawDataRow> RawData { get; } = new();
    [ObservableProperty] private RawDataRow? _selectedRow;
    [ObservableProperty] private bool _isPreviewOverlayVisible;
    [ObservableProperty] private bool _isParserSettingsExpanded = false;
    [ObservableProperty] private ObservableCollection<PreviewRow> _previewData = new();
    [ObservableProperty] private ObservableCollection<PreviewRow> _parserPreviewRows = new();
    [ObservableProperty] private List<string> _columnNames = new();
    [ObservableProperty] private List<string> _optionalColumnNames = new() { "(Keine / Ignorieren)" };
    [ObservableProperty] private int _selectedBezIndex = 0;
    [ObservableProperty] private int _selectedSnIndex = 1;
    [ObservableProperty] private int _selectedNr2OptionIndex = 0;
    [ObservableProperty] private int _selectedNr3OptionIndex = 0;

    public List<string> DelimiterOptions { get; } = new()
    {
        "Automatisch erkennen",
        "Komma (,)",
        "Semikolon (;)",
        "Tabulator (Tab)",
        "Leerzeichen",
        "Benutzerdefiniert"
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomDelimiterSelected))]
    private int _selectedDelimiterIndex = 0;

    public bool IsCustomDelimiterSelected => SelectedDelimiterIndex == 5;

    [ObservableProperty] private string _customDelimiter = "|";
    [ObservableProperty] private bool _respectQuotes = true;
    [ObservableProperty] private bool _firstRowIsHeader = true;
    [ObservableProperty] private bool _trimWhitespace = true;
    [ObservableProperty] private bool _removeQuotesAfterParse = true;
    [ObservableProperty] private string _stripCharacters = string.Empty;
    [ObservableProperty] private bool _hasSavedPattern = false;
    [ObservableProperty] private bool _autoApplySavedPattern = false;
    [ObservableProperty] private int _expectedColumnCount = 0;
    [ObservableProperty] private int _savedBezIndex = 0;
    [ObservableProperty] private int _savedSnIndex = 1;
    [ObservableProperty] private int _savedNr2OptionIndex = 0;
    [ObservableProperty] private int _savedNr3OptionIndex = 0;
    [ObservableProperty] private string _detectedDelimiterInfo = string.Empty;
    [ObservableProperty] private string _lastLoadedFileName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImportWarning))]
    private string _importWarningMessage = string.Empty;

    public bool HasImportWarning => !string.IsNullOrWhiteSpace(ImportWarningMessage);

    [ObservableProperty] private bool _hasLastLoadedFile = false;

    partial void OnSelectedDelimiterIndexChanged(int value) => TriggerLiveReparse();
    partial void OnCustomDelimiterChanged(string value) => TriggerLiveReparse();
    partial void OnRespectQuotesChanged(bool value) => TriggerLiveReparse();
    partial void OnFirstRowIsHeaderChanged(bool value) => TriggerLiveReparse();
    partial void OnTrimWhitespaceChanged(bool value) => TriggerLiveReparse();
    partial void OnRemoveQuotesAfterParseChanged(bool value) => TriggerLiveReparse();
    partial void OnStripCharactersChanged(string value) => TriggerLiveReparse();

    partial void OnAutoApplySavedPatternChanged(bool value)
    {
        if (!_isLoadingConfig) SaveConfigCallback?.Invoke();
    }

    private void TriggerLiveReparse()
    {
        if (_isLoadingConfig || !HasLastLoadedFile) return;
        ReparseLoadedSource(isInitialLoad: false);
    }

    public void LoadImportConfig(ImportPatternConfig config)
    {
        _isLoadingConfig = true;
        try
        {
            HasSavedPattern = config.HasSavedPattern;
            AutoApplySavedPattern = config.AutoApplySavedPattern;
            ExpectedColumnCount = config.ExpectedColumnCount;

            SelectedDelimiterIndex = Math.Clamp(config.SelectedDelimiterIndex, 0, DelimiterOptions.Count - 1);
            CustomDelimiter = config.CustomDelimiter ?? "|";
            RespectQuotes = config.RespectQuotes;
            FirstRowIsHeader = config.FirstRowIsHeader;
            TrimWhitespace = config.TrimWhitespace;
            RemoveQuotesAfterParse = config.RemoveQuotesAfterParse;
            StripCharacters = config.StripCharacters ?? string.Empty;

            SavedBezIndex = config.SavedBezIndex;
            SavedSnIndex = config.SavedSnIndex;
            SavedNr2OptionIndex = config.SavedNr2OptionIndex;
            SavedNr3OptionIndex = config.SavedNr3OptionIndex;
        }
        finally
        {
            _isLoadingConfig = false;
        }
    }

    public ImportPatternConfig ExportImportConfig()
    {
        return new ImportPatternConfig
        {
            HasSavedPattern = HasSavedPattern,
            AutoApplySavedPattern = AutoApplySavedPattern,
            ExpectedColumnCount = ExpectedColumnCount,

            SelectedDelimiterIndex = SelectedDelimiterIndex,
            CustomDelimiter = CustomDelimiter,
            RespectQuotes = RespectQuotes,
            FirstRowIsHeader = FirstRowIsHeader,
            TrimWhitespace = TrimWhitespace,
            RemoveQuotesAfterParse = RemoveQuotesAfterParse,
            StripCharacters = StripCharacters,

            SavedBezIndex = SavedBezIndex,
            SavedSnIndex = SavedSnIndex,
            SavedNr2OptionIndex = SavedNr2OptionIndex,
            SavedNr3OptionIndex = SavedNr3OptionIndex
        };
    }

    [RelayCommand]
    private void ToggleParserSettings()
    {
        IsParserSettingsExpanded = !IsParserSettingsExpanded;
    }

    [RelayCommand]
    private void SaveImportPattern()
    {
        SavedBezIndex = SelectedBezIndex;
        SavedSnIndex = SelectedSnIndex;
        SavedNr2OptionIndex = SelectedNr2OptionIndex;
        SavedNr3OptionIndex = SelectedNr3OptionIndex;
        ExpectedColumnCount = ColumnNames.Count;
        HasSavedPattern = true;
        ImportWarningMessage = string.Empty;

        SaveConfigCallback?.Invoke();
        SystemLogger.Add($"Import-Muster als Standard gespeichert ({ExpectedColumnCount} Spalten).");
    }

    [RelayCommand]
    private void ReopenImportWizard()
    {
        if (!HasLastLoadedFile) return;

        _isReimportMode = true;
        ImportWarningMessage = string.Empty;
        IsPreviewOverlayVisible = true;
    }

    [RelayCommand]
    private void RemoveDuplicates()
    {
        var distinctItems = RawData
            .GroupBy(x => x.Seriennummer)
            .Select(g => g.First())
            .ToList();

        RawData.Clear();
        foreach (var item in distinctItems) RawData.Add(item);
    }

    [RelayCommand]
    private void SortData()
    {
        var sorted = RawData
            .OrderBy(x => x.Teilebezeichnung)
            .ThenBy(x => x.Seriennummer)
            .ToList();

        RawData.Clear();
        foreach (var item in sorted) RawData.Add(item);

        SystemLogger.Add("Rohdaten wurden alphabetisch und numerisch sortiert.");
    }

    [RelayCommand]
    private void ClearData()
    {
        RawData.Clear();
        _lastImportedBatch.Clear();
    }

    [RelayCommand]
    private void AddRow()
    {
        RawData.Add(new RawDataRow { Teilebezeichnung = "Neues Teil", Seriennummer = "Neue SN" });
    }

    [RelayCommand]
    private void DeleteRow()
    {
        if (SelectedRow != null)
        {
            _lastImportedBatch.Remove(SelectedRow);
            RawData.Remove(SelectedRow);
        }
    }

    [RelayCommand]
    private async Task LoadDataAsync()
    {
        var desktop = Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        if (desktop?.MainWindow == null) return;

        var files = await desktop.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Daten auswählen (*.csv, *.txt, *.xlsx)",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Rohdaten (CSV, TXT, Excel)") { Patterns = new[] { "*.csv", "*.txt", "*.xlsx" } },
                FilePickerFileTypes.All
            }
        });

        if (files.Count > 0)
        {
            await ProcessFileAsync(files[0]);
        }
    }

    public async Task ProcessFileAsync(IStorageFile file)
    {
        _lastRawLines.Clear();
        _lastExcelRows.Clear();
        _isReimportMode = false;
        ImportWarningMessage = string.Empty;

        try
        {
            string? localPath = file.TryGetLocalPath();
            _isLastFileExcel = file.Name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase);

            await using Stream stream = !string.IsNullOrWhiteSpace(localPath) && File.Exists(localPath)
                ? new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                : await file.OpenReadAsync();

            if (_isLastFileExcel)
            {
                var rows = MiniExcelLibs.MiniExcel.Query(stream, useHeaderRow: false);
                foreach (var rowObj in rows)
                {
                    if (rowObj is IDictionary<string, object> row)
                    {
                        var cols = row.Values.Select(v => v?.ToString() ?? "").ToArray();
                        if (cols.All(string.IsNullOrWhiteSpace)) continue;
                        _lastExcelRows.Add(cols);
                    }
                }
            }
            else
            {
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                string? line;
                while ((line = await reader.ReadLineAsync()) != null)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        _lastRawLines.Add(line);
                }
            }

            LastLoadedFileName = file.Name;
            HasLastLoadedFile = _lastRawLines.Count > 0 || _lastExcelRows.Count > 0;
        }
        catch (Exception ex)
        {
            SystemLogger.Add($"Fehler beim Laden von '{file.Name}': {ex.Message}");
            return;
        }

        if (!HasLastLoadedFile) return;

        int parsedCols = ReparseLoadedSource(isInitialLoad: true);
        if (parsedCols == 0) return;

        if (AutoApplySavedPattern && HasSavedPattern)
        {
            if (parsedCols == ExpectedColumnCount)
            {
                ApplySavedColumnIndices(parsedCols);
                ExecuteImportFromPreview(isAutoImport: true);
                return;
            }
            else
            {
                ImportWarningMessage = $"Spaltenanzahl weicht vom gespeicherten Muster ab (erwartet: {ExpectedColumnCount}, gefunden: {parsedCols}). Bitte Zuordnung prüfen.";
                SystemLogger.Add($"Auto-Import übersprungen: {ImportWarningMessage}");
            }
        }
        else if (HasSavedPattern && parsedCols == ExpectedColumnCount)
        {
            ApplySavedColumnIndices(parsedCols);
        }

        IsPreviewOverlayVisible = true;
    }

    private int ReparseLoadedSource(bool isInitialLoad)
    {
        _rawRecordsCache.Clear();
        int maxCols = 0;

        if (_isLastFileExcel)
        {
            DetectedDelimiterInfo = "Excel-Tabelle (.xlsx)";
            foreach (var rawRow in _lastExcelRows)
            {
                var cleaned = rawRow.Select(CleanCell).ToArray();
                if (cleaned.Length > maxCols) maxCols = cleaned.Length;
                _rawRecordsCache.Add(cleaned);
            }
        }
        else
        {
            char? delimiter = ResolveDelimiter(_lastRawLines, out string infoText);
            DetectedDelimiterInfo = infoText;

            foreach (var line in _lastRawLines)
            {
                string[] columns;
                if (delimiter.HasValue)
                {
                    columns = ParseDelimitedLine(line, delimiter.Value);
                }
                else if (line.Contains("\"\" \"\""))
                {
                    columns = line.Trim().Trim('"').Split(new[] { "\"\" \"\"" }, StringSplitOptions.None)
                                  .Select(CleanCell).ToArray();
                }
                else
                {
                    columns = ParseDelimitedLine(line, ' ');
                }

                if (columns.Length > maxCols) maxCols = columns.Length;
                if (columns.Length > 0) _rawRecordsCache.Add(columns);
            }
        }

        if (_rawRecordsCache.Count == 0 || maxCols == 0) return 0;

        bool useHeader = FirstRowIsHeader && _rawRecordsCache.Count > 1;
        string[]? headerRow = useHeader ? _rawRecordsCache[0] : null;
        var dataRows = useHeader ? _rawRecordsCache.Skip(1).ToList() : _rawRecordsCache;

        var colNames = new List<string>();
        for (int i = 0; i < maxCols; i++)
        {
            string headerTitle = headerRow != null && i < headerRow.Length && !string.IsNullOrWhiteSpace(headerRow[i])
                ? $"Spalte {i + 1}: {headerRow[i]}"
                : $"Spalte {i + 1}";
            colNames.Add(headerTitle);
        }

        var optNames = new List<string> { "(Keine / Ignorieren)" };
        optNames.AddRange(colNames);

        ColumnNames = colNames;
        OptionalColumnNames = optNames;

        if (isInitialLoad)
        {
            var sampleRow = dataRows.FirstOrDefault() ?? _rawRecordsCache[0];
            var nonEmptyIndices = sampleRow.Select((val, idx) => new { val, idx })
                                           .Where(x => !string.IsNullOrWhiteSpace(x.val))
                                           .Select(x => x.idx).ToList();

            SelectedBezIndex = nonEmptyIndices.Count > 0 ? nonEmptyIndices[0] : 0;
            SelectedSnIndex = nonEmptyIndices.Count > 1 ? nonEmptyIndices[1] : Math.Min(1, maxCols - 1);
            SelectedNr2OptionIndex = 0;
            SelectedNr3OptionIndex = 0;
        }
        else
        {
            SelectedBezIndex = Math.Clamp(SelectedBezIndex, 0, maxCols - 1);
            SelectedSnIndex = Math.Clamp(SelectedSnIndex, 0, maxCols - 1);
            SelectedNr2OptionIndex = Math.Clamp(SelectedNr2OptionIndex, 0, maxCols);
            SelectedNr3OptionIndex = Math.Clamp(SelectedNr3OptionIndex, 0, maxCols);
        }

        PreviewData.Clear();
        ParserPreviewRows.Clear();

        for (int i = 0; i < dataRows.Count; i++)
        {
            var previewRow = new PreviewRow(dataRows[i]);
            PreviewData.Add(previewRow);
            if (i < 3) ParserPreviewRows.Add(previewRow);
        }

        return maxCols;
    }

    private void ApplySavedColumnIndices(int maxCols)
    {
        SelectedBezIndex = Math.Clamp(SavedBezIndex, 0, maxCols - 1);
        SelectedSnIndex = Math.Clamp(SavedSnIndex, 0, maxCols - 1);
        SelectedNr2OptionIndex = Math.Clamp(SavedNr2OptionIndex, 0, maxCols);
        SelectedNr3OptionIndex = Math.Clamp(SavedNr3OptionIndex, 0, maxCols);
    }

    private char? ResolveDelimiter(List<string> lines, out string infoText)
    {
        switch (SelectedDelimiterIndex)
        {
            case 1: infoText = "Trennzeichen: Komma (,)"; return ',';
            case 2: infoText = "Trennzeichen: Semikolon (;)"; return ';';
            case 3: infoText = "Trennzeichen: Tabulator"; return '\t';
            case 4: infoText = "Trennzeichen: Leerzeichen"; return ' ';
            case 5:
                char custom = !string.IsNullOrEmpty(CustomDelimiter) ? CustomDelimiter[0] : ',';
                infoText = $"Trennzeichen: Benutzerdefiniert ({custom})";
                return custom;
            default:
                int semicolons = 0, tabs = 0, commas = 0;
                foreach (var line in lines.Take(10))
                {
                    bool inQuotes = false;
                    foreach (char c in line)
                    {
                        if (c == '"' && RespectQuotes) inQuotes = !inQuotes;
                        else if (!inQuotes)
                        {
                            if (c == ';') semicolons++;
                            else if (c == '\t') tabs++;
                            else if (c == ',') commas++;
                        }
                    }
                }

                if (semicolons == 0 && tabs == 0 && commas == 0)
                {
                    infoText = "Auto-Erkennung: Leerzeichen";
                    return null;
                }

                if (semicolons >= tabs && semicolons >= commas) { infoText = "Auto-Erkennung: Semikolon (;)"; return ';'; }
                if (tabs >= semicolons && tabs >= commas) { infoText = "Auto-Erkennung: Tabulator"; return '\t'; }
                infoText = "Auto-Erkennung: Komma (,)";
                return ',';
        }
    }

    private string[] ParseDelimitedLine(string line, char delimiter)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];

            if (c == '"' && RespectQuotes)
            {
                if (!inQuotes && current.ToString().Trim().Length == 0)
                {
                    current.Clear();
                    inQuotes = true;
                }
                else if (inQuotes)
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == delimiter && !inQuotes)
            {
                if (delimiter == ' ' && current.Length == 0) continue;
                result.Add(CleanCell(current.ToString()));
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        result.Add(CleanCell(current.ToString()));
        return result.ToArray();
    }

    private string CleanCell(string raw)
    {
        string value = raw;

        if (RemoveQuotesAfterParse)
            value = value.Replace("\"", "");

        if (!string.IsNullOrEmpty(StripCharacters))
        {
            foreach (char ch in StripCharacters)
                value = value.Replace(ch.ToString(), "");
        }

        if (TrimWhitespace)
            value = value.Trim();

        return value;
    }

    [RelayCommand]
    private void CancelPreview()
    {
        _isReimportMode = false;
        IsPreviewOverlayVisible = false;
    }

    [RelayCommand]
    private void ConfirmImport()
    {
        ExecuteImportFromPreview(isAutoImport: false);
    }

    private void ExecuteImportFromPreview(bool isAutoImport)
    {
        if (_isReimportMode && _lastImportedBatch.Count > 0)
        {
            foreach (var oldRow in _lastImportedBatch)
            {
                RawData.Remove(oldRow);
            }
        }

        _lastImportedBatch.Clear();

        int nr2Idx = SelectedNr2OptionIndex > 0 ? SelectedNr2OptionIndex - 1 : -1;
        int nr3Idx = SelectedNr3OptionIndex > 0 ? SelectedNr3OptionIndex - 1 : -1;

        foreach (var row in PreviewData)
        {
            if (!row.IsIncluded) continue;

            string bez = SelectedBezIndex >= 0 && SelectedBezIndex < row.RawData.Length ? row.RawData[SelectedBezIndex] : "";
            string sn = SelectedSnIndex >= 0 && SelectedSnIndex < row.RawData.Length ? row.RawData[SelectedSnIndex] : "";
            string nr2 = nr2Idx >= 0 && nr2Idx < row.RawData.Length ? row.RawData[nr2Idx] : "";
            string nr3 = nr3Idx >= 0 && nr3Idx < row.RawData.Length ? row.RawData[nr3Idx] : "";

            if (!string.IsNullOrWhiteSpace(bez) || !string.IsNullOrWhiteSpace(sn))
            {
                var newRow = new RawDataRow
                {
                    Teilebezeichnung = bez,
                    Seriennummer = sn,
                    SecondNumber = nr2,
                    ThirdNumber = nr3
                };

                RawData.Add(newRow);
                _lastImportedBatch.Add(newRow);
            }
        }

        string modeLabel = isAutoImport ? "Auto-Import" : (_isReimportMode ? "Re-Import" : "Import");
        SystemLogger.Add($"{modeLabel}: {_lastImportedBatch.Count} Datensätze aus '{LastLoadedFileName}' übernommen.");

        _isReimportMode = false;
        IsPreviewOverlayVisible = false;
    }
}