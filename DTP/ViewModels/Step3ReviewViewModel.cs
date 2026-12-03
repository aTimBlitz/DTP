using CommunityToolkit.Mvvm.ComponentModel;
using DTP.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace DTP.ViewModels;

public partial class SerialNumberEntry : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayText))]
    private string _serialNumber = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayText))]
    [NotifyPropertyChangedFor(nameof(HasSecondNumber))]
    private string _secondNumber = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayText))]
    [NotifyPropertyChangedFor(nameof(HasThirdNumber))]
    private string _thirdNumber = string.Empty;

    [ObservableProperty]
    private bool _isMissing = false;

    [ObservableProperty]
    private bool _isBeingDragged = false;

    public bool HasSecondNumber => !string.IsNullOrWhiteSpace(SecondNumber);
    public bool HasThirdNumber => !string.IsNullOrWhiteSpace(ThirdNumber);

    public string DisplayText
    {
        get
        {
            if (IsMissing) return SerialNumber;
            var parts = new List<string> { SerialNumber };
            if (!string.IsNullOrWhiteSpace(SecondNumber)) parts.Add($"Nr2: {SecondNumber}");
            if (!string.IsNullOrWhiteSpace(ThirdNumber)) parts.Add($"Nr3: {ThirdNumber}");
            return string.Join("  |  ", parts);
        }
    }

    public override string ToString() => DisplayText;
}

public partial class PartGroup : ObservableObject
{
    [ObservableProperty] private string _partName = string.Empty;

    public ObservableCollection<SerialNumberEntry> SerialNumbers { get; } = new();
}

public partial class OrderPackage : ObservableObject
{
    [ObservableProperty] private string _orderName = string.Empty;

    public ObservableCollection<GlobalFieldValue> LocalMetadata { get; } = new();
    public ObservableCollection<PartGroup> AssignedParts { get; } = new();
}

public partial class Step3ReviewViewModel : ViewModelBase
{
    public ObservableCollection<PartGroup> LeftoverPool { get; } = new();
    public ObservableCollection<OrderPackage> Orders { get; } = new();

    public void GenerateOrders(
        ObservableCollection<RawDataRow> rawData,
        ObservableCollection<PartDistributionItem> rules,
        int targetOrderCount,
        IEnumerable<string> customLocalKeys,
        string userTag,
        string targetDate,
        IEnumerable<GlobalFieldValue> globalValues)
    {
        Orders.Clear();
        LeftoverPool.Clear();

        var pool = new Dictionary<string, Queue<SerialNumberEntry>>();
        foreach (var row in rawData.Where(x => !string.IsNullOrWhiteSpace(x.Teilebezeichnung) && !string.IsNullOrWhiteSpace(x.Seriennummer)))
        {
            if (!pool.ContainsKey(row.Teilebezeichnung))
                pool[row.Teilebezeichnung] = new Queue<SerialNumberEntry>();

            pool[row.Teilebezeichnung].Enqueue(new SerialNumberEntry
            {
                SerialNumber = row.Seriennummer,
                SecondNumber = row.SecondNumber,
                ThirdNumber = row.ThirdNumber
            });
        }

        for (int i = 1; i <= targetOrderCount; i++)
        {
            var newOrder = new OrderPackage { OrderName = $"Auftrag #{i}" };

            newOrder.LocalMetadata.Add(new GlobalFieldValue { Key = "Nutzer", Value = userTag });
            newOrder.LocalMetadata.Add(new GlobalFieldValue { Key = "Datum", Value = targetDate });

            foreach (var g in globalValues)
            {
                newOrder.LocalMetadata.Add(new GlobalFieldValue { Key = g.Key, Value = g.Value });
            }

            newOrder.LocalMetadata.Add(new GlobalFieldValue { Key = "Auftrag", Value = "" });
            foreach (var key in customLocalKeys)
            {
                newOrder.LocalMetadata.Add(new GlobalFieldValue { Key = key, Value = "" });
            }

            foreach (var rule in rules)
            {
                if (rule.ItemsPerPackage > 0 && pool.ContainsKey(rule.Teilebezeichnung))
                {
                    var partGroup = new PartGroup { PartName = rule.Teilebezeichnung };
                    for (int j = 0; j < rule.ItemsPerPackage; j++)
                    {
                        if (pool[rule.Teilebezeichnung].Count > 0)
                            partGroup.SerialNumbers.Add(pool[rule.Teilebezeichnung].Dequeue());
                        else
                            partGroup.SerialNumbers.Add(new SerialNumberEntry { SerialNumber = "FEHLT!", IsMissing = true });
                    }
                    newOrder.AssignedParts.Add(partGroup);
                }
            }
            Orders.Add(newOrder);
        }

        foreach (var kvp in pool)
        {
            if (kvp.Value.Count > 0)
            {
                var leftoverGroup = new PartGroup { PartName = kvp.Key };
                while (kvp.Value.Count > 0) leftoverGroup.SerialNumbers.Add(kvp.Value.Dequeue());
                LeftoverPool.Add(leftoverGroup);
            }
        }

        SystemLogger.Add($"Verteilung abgeschlossen: {Orders.Count} Aufträge generiert. Übrige SNs im Pool abgelegt.");
    }

    public void MoveSerialNumber(
        ObservableCollection<SerialNumberEntry> sourceList,
        PartGroup? sourceGroup,
        ObservableCollection<SerialNumberEntry>? targetList,
        SerialNumberEntry item,
        int insertIndex = -1,
        bool dropToLeftoverPool = false)
    {
        if (item.IsMissing) return;

        if (dropToLeftoverPool && targetList == null)
        {
            string partName = sourceGroup?.PartName ?? "Unbekannt";
            var leftoverGroup = LeftoverPool.FirstOrDefault(g => g.PartName == partName);
            if (leftoverGroup == null)
            {
                leftoverGroup = new PartGroup { PartName = partName };
                LeftoverPool.Add(leftoverGroup);
            }
            targetList = leftoverGroup.SerialNumbers;
        }

        if (targetList == null) return;

        if (ReferenceEquals(sourceList, targetList))
        {
            int oldIndex = sourceList.IndexOf(item);
            if (oldIndex < 0) return;

            int newIndex = insertIndex >= 0 ? insertIndex : targetList.Count - 1;
            if (newIndex > oldIndex) newIndex--;
            newIndex = Math.Clamp(newIndex, 0, targetList.Count - 1);

            if (oldIndex != newIndex)
            {
                sourceList.Move(oldIndex, newIndex);
            }
            return;
        }

        sourceList.Remove(item);

        if (sourceGroup != null && LeftoverPool.Contains(sourceGroup) && sourceGroup.SerialNumbers.Count == 0)
        {
            LeftoverPool.Remove(sourceGroup);
        }

        if (insertIndex >= 0 && insertIndex < targetList.Count && targetList[insertIndex].IsMissing)
        {
            targetList[insertIndex] = item;
        }
        else if (!dropToLeftoverPool && targetList.FirstOrDefault(x => x.IsMissing) is { } missingDummy)
        {
            int missingIdx = targetList.IndexOf(missingDummy);
            targetList[missingIdx] = item;
        }
        else
        {
            int idx = insertIndex >= 0 && insertIndex <= targetList.Count ? insertIndex : targetList.Count;
            targetList.Insert(idx, item);
        }
    }
}