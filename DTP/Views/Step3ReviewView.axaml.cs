using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using DTP.ViewModels;
using System;
using System.Collections.ObjectModel;
using System.Linq;

namespace DTP.Views;

public partial class Step3ReviewView : UserControl
{
    private Point _dragStartPoint;
    private bool _isDragging;

    private SerialNumberEntry? _pendingItem;
    private ObservableCollection<SerialNumberEntry>? _pendingSourceList;
    private PartGroup? _pendingSourceGroup;

    private SerialNumberEntry? _draggedItem;
    private ObservableCollection<SerialNumberEntry>? _sourceList;
    private PartGroup? _sourceGroup;
    private ObservableCollection<SerialNumberEntry>? _currentTargetList;
    private int _currentInsertIndex = -1;
    private bool _currentDropToLeftoverPool = false;
    private Border? _highlightedCard;
    private IBrush? _originalCardBorderBrush;
    private static readonly IBrush ActiveBorderBrush = new SolidColorBrush(Color.Parse("#2196F3"));

    public Step3ReviewView()
    {
        InitializeComponent();
    }

    private void OnItemPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control control || !e.GetCurrentPoint(RootGrid).Properties.IsLeftButtonPressed)
            return;

        if (control.DataContext is not SerialNumberEntry entry || entry.IsMissing)
            return;

        var listBox = control.FindAncestorOfType<ListBox>();
        if (listBox?.ItemsSource is not ObservableCollection<SerialNumberEntry> sourceList)
            return;

        _dragStartPoint = e.GetPosition(RootGrid);
        _pendingItem = entry;
        _pendingSourceList = sourceList;
        _pendingSourceGroup = listBox.DataContext as PartGroup;
        _isDragging = false;
    }

    private void OnRootPointerMoved(object? sender, PointerEventArgs e)
    {
        var pos = e.GetPosition(RootGrid);

        if (!e.GetCurrentPoint(RootGrid).Properties.IsLeftButtonPressed)
        {
            if (_isDragging || _pendingItem != null)
                ResetDragState(e.Pointer);
            return;
        }

        if (!_isDragging)
        {
            if (_pendingItem == null || _pendingSourceList == null)
                return;

            if (Math.Abs(pos.X - _dragStartPoint.X) <= 5 && Math.Abs(pos.Y - _dragStartPoint.Y) <= 5)
                return;

            _isDragging = true;
            _draggedItem = _pendingItem;
            _sourceList = _pendingSourceList;
            _sourceGroup = _pendingSourceGroup;

            _draggedItem.IsBeingDragged = true;

            DragGhostText.Text = _draggedItem.SerialNumber;

            DragGhostNr2Text.Text = $"Nr2: {_draggedItem.SecondNumber}";
            DragGhostNr2Text.IsVisible = _draggedItem.HasSecondNumber;

            DragGhostNr3Text.Text = $"Nr3: {_draggedItem.ThirdNumber}";
            DragGhostNr3Text.IsVisible = _draggedItem.HasThirdNumber;

            DragGhost.IsVisible = true;

            e.Pointer.Capture(RootGrid);
            Focus();
        }

        if (_draggedItem == null) return;

        Canvas.SetLeft(DragGhost, pos.X + 12);
        Canvas.SetTop(DragGhost, pos.Y - 12);

        UpdateDropPreview(pos);
    }

    private void UpdateDropPreview(Point pos)
    {
        _currentTargetList = null;
        _currentInsertIndex = -1;
        _currentDropToLeftoverPool = false;

        var visuals = RootGrid.GetVisualsAt(pos).ToList();

        var targetListBoxItem = visuals
            .Select(v => v as ListBoxItem ?? v.FindAncestorOfType<ListBoxItem>())
            .FirstOrDefault(lbi => lbi != null && lbi.IsVisible && lbi.DataContext is SerialNumberEntry entry && !entry.IsBeingDragged);

        if (targetListBoxItem != null && targetListBoxItem.DataContext is SerialNumberEntry targetEntry)
        {
            var parentListBox = targetListBoxItem.FindAncestorOfType<ListBox>();
            if (parentListBox?.ItemsSource is ObservableCollection<SerialNumberEntry> list)
            {
                _currentTargetList = list;
                HighlightEnclosingCard(parentListBox);

                int itemIndex = list.IndexOf(targetEntry);
                var itemTopLeft = targetListBoxItem.TranslatePoint(new Point(0, 0), RootGrid);

                if (itemTopLeft.HasValue && itemIndex >= 0)
                {
                    double itemHeight = targetListBoxItem.Bounds.Height;
                    double itemWidth = targetListBoxItem.Bounds.Width;

                    if (targetEntry.IsMissing)
                    {
                        _currentInsertIndex = itemIndex;
                        ShowDropIndicator(itemTopLeft.Value.X, itemTopLeft.Value.Y + itemHeight - 1, itemWidth);
                    }
                    else
                    {
                        bool isUpperHalf = pos.Y < (itemTopLeft.Value.Y + itemHeight / 2.0);
                        _currentInsertIndex = isUpperHalf ? itemIndex : itemIndex + 1;

                        double lineY = isUpperHalf
                            ? itemTopLeft.Value.Y - 2
                            : itemTopLeft.Value.Y + itemHeight + 1;

                        ShowDropIndicator(itemTopLeft.Value.X, lineY, itemWidth);
                    }
                    return;
                }
            }
        }

        var partCardBorder = visuals
            .Select(v => v as Border ?? v.FindAncestorOfType<Border>())
            .FirstOrDefault(b => b != null && b.DataContext is PartGroup);

        if (partCardBorder != null && partCardBorder.DataContext is PartGroup targetGroup)
        {
            _currentTargetList = targetGroup.SerialNumbers;
            _currentInsertIndex = targetGroup.SerialNumbers.Count;
            SetCardHighlight(partCardBorder);

            var cardListBox = partCardBorder.FindDescendantOfType<ListBox>();
            if (cardListBox != null)
            {
                var lbTopLeft = cardListBox.TranslatePoint(new Point(0, 0), RootGrid);
                if (lbTopLeft.HasValue)
                {
                    double yPos = lbTopLeft.Value.Y + Math.Max(4, cardListBox.Bounds.Height - 4);
                    ShowDropIndicator(lbTopLeft.Value.X + 4, yPos, Math.Max(40, cardListBox.Bounds.Width - 8));
                    return;
                }
            }

            DropIndicator.IsVisible = false;
            return;
        }

        var poolBorder = visuals
            .Select(v => v as Border ?? v.FindAncestorOfType<Border>())
            .FirstOrDefault(b => b != null && Equals(b.Tag, "LeftoverPool"));

        if (poolBorder != null)
        {
            _currentDropToLeftoverPool = true;
            SetCardHighlight(poolBorder);
            DropIndicator.IsVisible = false;
            return;
        }

        ClearCardHighlight();
        DropIndicator.IsVisible = false;
    }

    private void OnRootPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_isDragging && _draggedItem != null && _sourceList != null && DataContext is Step3ReviewViewModel vm)
        {
            if (_currentTargetList != null || _currentDropToLeftoverPool)
            {
                vm.MoveSerialNumber(_sourceList, _sourceGroup, _currentTargetList, _draggedItem, _currentInsertIndex, _currentDropToLeftoverPool);
                e.Handled = true;
            }
        }

        ResetDragState(e.Pointer);
    }

    private void OnRootPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        ResetDragState(null);
    }

    private void OnControlKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && (_isDragging || _pendingItem != null))
        {
            ResetDragState(null);
            e.Handled = true;
        }
    }

    private void ResetDragState(IPointer? pointer)
    {
        if (_draggedItem != null)
        {
            _draggedItem.IsBeingDragged = false;
        }

        DragGhost.IsVisible = false;
        DropIndicator.IsVisible = false;
        ClearCardHighlight();

        if (pointer != null && Equals(pointer.Captured, RootGrid))
        {
            pointer.Capture(null);
        }

        _isDragging = false;
        _pendingItem = null;
        _pendingSourceList = null;
        _pendingSourceGroup = null;
        _draggedItem = null;
        _sourceList = null;
        _sourceGroup = null;
        _currentTargetList = null;
        _currentInsertIndex = -1;
        _currentDropToLeftoverPool = false;
    }

    private void ShowDropIndicator(double x, double y, double width)
    {
        Canvas.SetLeft(DropIndicator, x);
        Canvas.SetTop(DropIndicator, y);
        DropIndicator.Width = Math.Max(20, width);
        DropIndicator.IsVisible = true;
    }

    private void HighlightEnclosingCard(Control child)
    {
        var card = child.FindAncestorOfType<Border>();
        if (card != null && card.DataContext is PartGroup)
        {
            SetCardHighlight(card);
        }
    }

    private void SetCardHighlight(Border card)
    {
        if (ReferenceEquals(_highlightedCard, card)) return;
        ClearCardHighlight();

        _highlightedCard = card;
        _originalCardBorderBrush = card.BorderBrush;
        card.BorderBrush = ActiveBorderBrush;
    }

    private void ClearCardHighlight()
    {
        if (_highlightedCard != null)
        {
            _highlightedCard.BorderBrush = _originalCardBorderBrush;
            _highlightedCard = null;
            _originalCardBorderBrush = null;
        }
    }
}