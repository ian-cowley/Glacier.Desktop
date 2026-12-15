namespace Glacier.Desktop.Windowing;

using System;
using System.Collections.Generic;
using Glacier.Desktop.Grids;
using Glacier.Desktop.UI;
using Glacier.Desktop.UI.Containers;
using Glacier.Desktop.UI.Controls;

/// <summary>
/// Unified pointer, wheel, keyboard, focus, Tab-navigation, text, and IME input router
/// shared between <see cref="GlacierWindow"/> and native platform windows.
/// </summary>
public sealed class UiInputRouter
{
    private readonly List<VisualNode> _focusScratch = new();

    public PopupOverlayHost PopupHost { get; } = new();
    public VisualNode? FocusedNode { get; private set; }
    public VisualNode? HoveredNode { get; private set; }
    public VisualNode? CapturedNode { get; private set; }
    public CursorKind CurrentCursor { get; private set; } = CursorKind.Arrow;
    public InputModifiers CurrentModifiers { get; set; }

    public void SetFocus(VisualNode? node)
    {
        if (node != null && (!node.Focusable || !node.IsVisible || !node.IsEnabled))
        {
            node = null;
        }
        if (ReferenceEquals(FocusedNode, node)) return;

        if (FocusedNode != null)
        {
            FocusedNode.IsFocused = false;
        }
        FocusedNode = node;
        if (FocusedNode != null)
        {
            FocusedNode.IsFocused = true;
        }
    }

    public static MenuDropDown? FindActiveMenuDropDown(VisualNode? root)
    {
        if (root is null) return null;
        if (root is MenuBar mb && mb.ActiveDropDown != null) return mb.ActiveDropDown;
        int count = root.GetVisualChildCount();
        for (int i = 0; i < count; i++)
        {
            var found = FindActiveMenuDropDown(root.GetVisualChild(i));
            if (found != null) return found;
        }
        return null;
    }

    public static void CloseActiveMenus(VisualNode? root)
    {
        if (root is null) return;
        if (root is MenuBar mb) mb.CloseMenu();
        int count = root.GetVisualChildCount();
        for (int i = 0; i < count; i++)
        {
            CloseActiveMenus(root.GetVisualChild(i));
        }
    }

    public bool HandlePointerMove(VisualNode? root, float px, float py, bool isLeftButtonDown)
    {
        bool needsRender = false;
        CursorKind nextCursor = CursorKind.Arrow;

        if (CapturedNode != null)
        {
            if (CapturedNode is VirtualDataGrid capGrid && isLeftButtonDown && capGrid.HandleMouseMove(px, py, true))
            {
                needsRender = true;
            }
            else if (CapturedNode.OnPointerMove(px, py, isLeftButtonDown))
            {
                needsRender = true;
            }
            nextCursor = CapturedNode.GetPreferredCursor(px, py);
        }

        var activeDrop = FindActiveMenuDropDown(root);
        if (activeDrop != null)
        {
            var hitItem = activeDrop.HitTest(px, py);
            foreach (var itm in activeDrop.Items)
            {
                bool isHov = itm == hitItem && !itm.IsSeparator;
                if (itm.IsHovered != isHov)
                {
                    itm.IsHovered = isHov;
                    needsRender = true;
                }
            }

            if (hitItem is MenuItem m && !m.IsSeparator)
            {
                CurrentCursor = CursorKind.Hand;
                return needsRender;
            }

            if (root != null)
            {
                var hitRoot = root.HitTest(px, py);
                if (hitRoot is MenuItem topMi && topMi.IsTopLevel && topMi.MenuBar != null && topMi.MenuBar.OpenMenu != topMi)
                {
                    topMi.MenuBar.ToggleMenu(topMi);
                    needsRender = true;
                }
            }
        }

        VisualNode? hit = PopupHost.HitTest(px, py) ?? root?.HitTest(px, py);
        if (!ReferenceEquals(HoveredNode, hit))
        {
            if (HoveredNode is DesktopButton oldBtn && oldBtn.IsHovered)
            {
                oldBtn.IsHovered = false;
                needsRender = true;
            }
            HoveredNode = hit;
            if (hit is DesktopButton newBtn && !newBtn.IsHovered)
            {
                newBtn.IsHovered = true;
                needsRender = true;
            }
        }

        if (hit != null)
        {
            if (hit is MenuItem mi && mi.IsTopLevel)
            {
                nextCursor = CursorKind.Hand;
            }
            else
            {
                var c = hit.GetPreferredCursor(px, py);
                if (c != CursorKind.Arrow) nextCursor = c;
            }

            if (!ReferenceEquals(hit, CapturedNode) && hit.OnPointerMove(px, py, isLeftButtonDown))
            {
                needsRender = true;
            }
        }

        CurrentCursor = nextCursor;
        return needsRender;
    }

    public bool HandlePointerDown(VisualNode? root, float px, float py, int button, int clickCount = 1)
    {
        bool needsRender = false;

        // 1. Check PopupOverlayHost
        if (PopupHost.HasOverlays)
        {
            var overlayHit = PopupHost.HitTest(px, py);
            if (overlayHit != null)
            {
                VisualNode? cur = overlayHit;
                while (cur != null)
                {
                    if (cur.OnPointerDown(px, py, button, clickCount))
                    {
                        CapturedNode = cur;
                        return true;
                    }
                    cur = cur.Parent;
                }
                return true;
            }
            // Click outside non-modal overlay closes topmost non-modal overlay
            if (PopupHost.TopMost is not DialogOverlay)
            {
                PopupHost.Close(PopupHost.TopMost!);
                needsRender = true;
            }
        }

        // 2. Check MenuBar drop-down popup
        var curPopup = FindActiveMenuDropDown(root);
        if (curPopup != null)
        {
            var hitDrop = curPopup.HitTest(px, py);
            if (hitDrop is MenuItem dropItem && !dropItem.IsSeparator)
            {
                dropItem.PerformClick();
                CloseActiveMenus(root);
                return true;
            }

            var topHit = root?.HitTest(px, py);
            if (topHit is MenuItem topMi && topMi.IsTopLevel)
            {
                topMi.PerformClick();
                return true;
            }

            CloseActiveMenus(root);
            needsRender = true;
        }

        if (root is null) return needsRender;

        var hit = root.HitTest(px, py);
        if (hit == null)
        {
            SetFocus(null);
            return needsRender;
        }

        // Assign focus to hit node or nearest focusable ancestor
        VisualNode? focusTarget = hit;
        while (focusTarget != null && !focusTarget.Focusable)
        {
            focusTarget = focusTarget.Parent;
        }
        SetFocus(focusTarget);

        if (hit is MenuItem item)
        {
            item.PerformClick();
            return true;
        }

        if (hit is VirtualDataGrid grid)
        {
            CapturedNode = grid;
            SetFocus(grid);
            if (grid.HandleMouseDown(px, py)) needsRender = true;
            return needsRender;
        }

        // Bubble pointer down up the parent chain
        VisualNode? target = hit;
        while (target != null)
        {
            if (target.OnPointerDown(px, py, button, clickCount))
            {
                CapturedNode = target;
                return true;
            }
            target = target.Parent;
        }

        return needsRender;
    }

    public bool HandlePointerUp(float px, float py, int button)
    {
        bool needsRender = false;
        if (CapturedNode != null)
        {
            if (CapturedNode is VirtualDataGrid grid)
            {
                grid.HandleMouseUp();
                needsRender = true;
            }
            else if (CapturedNode.OnPointerUp(px, py, button))
            {
                needsRender = true;
            }
            CapturedNode = null;
        }

        if (HoveredNode is DesktopButton btn && btn.IsPressed)
        {
            btn.IsPressed = false;
            needsRender = true;
        }
        return needsRender;
    }

    public bool HandlePointerWheel(VisualNode? root, float px, float py, float deltaY)
    {
        if (root is null) return false;
        var hit = PopupHost.HitTest(px, py) ?? root.HitTest(px, py);
        VisualNode? cur = hit;
        while (cur != null)
        {
            if (cur is VirtualDataGrid grid)
            {
                grid.ScrollBy(-deltaY);
                return true;
            }
            if (cur.OnPointerWheel(px, py, deltaY))
            {
                return true;
            }
            cur = cur.Parent;
        }

        var fallbackGrid = FindFirstGrid(root);
        if (fallbackGrid != null)
        {
            fallbackGrid.ScrollBy(-deltaY);
            return true;
        }
        return false;
    }

    public bool HandleKeyDown(VisualNode? root, int virtualKey, InputModifiers modifiers)
    {
        CurrentModifiers = modifiers;

        if (virtualKey == 0x1B) // Escape
        {
            if (PopupHost.HasOverlays && PopupHost.TopMost != null)
            {
                if (!PopupHost.TopMost.OnKeyDown(virtualKey, modifiers))
                {
                    PopupHost.Close(PopupHost.TopMost);
                }
                return true;
            }
            if (FindActiveMenuDropDown(root) != null)
            {
                CloseActiveMenus(root);
                return true;
            }
        }

        if (virtualKey == 0x09 && root != null) // Tab / Shift+Tab focus cycle
        {
            CycleFocus(root, reverse: (modifiers & InputModifiers.Shift) != 0);
            return true;
        }

        if (FocusedNode != null && FocusedNode.OnKeyDown(virtualKey, modifiers))
        {
            return true;
        }

        return false;
    }

    public bool HandleKeyUp(int virtualKey, InputModifiers modifiers)
    {
        CurrentModifiers = modifiers;
        return FocusedNode != null && FocusedNode.OnKeyUp(virtualKey, modifiers);
    }

    public bool HandleTextInput(int codePoint)
    {
        return FocusedNode != null && FocusedNode.OnTextInput(codePoint);
    }

    public bool HandleImeComposition(string? text, bool isCommit)
    {
        return FocusedNode != null && FocusedNode.OnImeComposition(text, isCommit);
    }

    private void CycleFocus(VisualNode root, bool reverse)
    {
        _focusScratch.Clear();
        CollectFocusable(root, _focusScratch);
        if (_focusScratch.Count == 0) return;

        int currentIdx = FocusedNode != null ? _focusScratch.IndexOf(FocusedNode) : -1;
        int nextIdx = currentIdx < 0
            ? (reverse ? _focusScratch.Count - 1 : 0)
            : (reverse ? (currentIdx - 1 + _focusScratch.Count) % _focusScratch.Count : (currentIdx + 1) % _focusScratch.Count);
        SetFocus(_focusScratch[nextIdx]);
    }

    private static void CollectFocusable(VisualNode node, List<VisualNode> output)
    {
        if (!node.IsVisible || !node.IsEnabled) return;
        if (node.Focusable) output.Add(node);
        int count = node.GetVisualChildCount();
        for (int i = 0; i < count; i++)
        {
            CollectFocusable(node.GetVisualChild(i), output);
        }
    }

    private static VirtualDataGrid? FindFirstGrid(VisualNode node)
    {
        if (node is VirtualDataGrid grid) return grid;
        int count = node.GetVisualChildCount();
        for (int i = 0; i < count; i++)
        {
            var found = FindFirstGrid(node.GetVisualChild(i));
            if (found != null) return found;
        }
        return null;
    }
}
