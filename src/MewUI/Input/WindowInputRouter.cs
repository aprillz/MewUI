using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Input;

/// <summary>
/// Routes window-level raw input events to the appropriate UI elements (hit testing, mouse-over updates, bubbling).
/// </summary>
internal static class WindowInputRouter
{
    internal static UIElement? GetInputBubbleParent(Window window, UIElement current)
    {
        // Bubble across popup roots back to their owners.
        // This keeps input semantics closer to WPF: a click/wheel inside a popup can be handled by the owning control.
        if (window.TryGetPopupOwner(current, out var owner) && !ReferenceEquals(owner, current))
        {
            return owner;
        }

        return current.Parent as UIElement;
    }

    /// <summary>
    /// Updates the current mouse-over element and the window's mouse-over chain.
    /// </summary>
    public static void UpdateMouseOver(Window window, UIElement? newLeaf)
    {
        // A handler can close or hide the window while its input is still being routed; nothing in it may become hovered then.
        if (window.IsClosed || window.IsHidden)
        {
            newLeaf = null;
        }

        if (ReferenceEquals(window.MouseOverElement, newLeaf))
        {
            return;
        }

        window.UpdateMouseOverChain(window.MouseOverElement, newLeaf);
        window.SetMouseOverElement(newLeaf);
        window.UpdateCursorForElement(newLeaf);
    }

    /// <summary>Whether the device reports an in-range position that drives mouse-over; a finger does not, a pen does.</summary>
    private static bool ProducesHover(PointerType pointerType) => pointerType != PointerType.Touch;

    /// <summary>
    /// Ends the current pointer sequence without a release: drops any drag candidate or session,
    /// releases capture (notifying its owner), and clears mouse-over.
    /// </summary>
    internal static void PointerCancel(Window window)
    {
        WindowDragDropRouter.OnPointerCancel();
        window.ReleaseMouseCapture();
        UpdateMouseOver(window, null);
    }

    /// <summary>
    /// Reports a touch or pen contact going down. Positions are window surface DIPs and
    /// <paramref name="timestamp"/> is in <see cref="System.Diagnostics.Stopwatch"/> ticks, taken when the
    /// platform generated the event. The mouse keeps arriving through <see cref="MouseButton(Window, Point, Point, MewUI.MouseButton, bool, bool, bool, bool, int, ModifierKeys)"/>.
    /// </summary>
    internal static void PointerDown(Window window, int pointerId, PointerType pointerType, Point position, Point screenPosition, long timestamp, ModifierKeys modifiers)
    {
        if (TouchInputGate.IsSupported)
        {
            window.PointerGestures.Down(pointerId, pointerType, position, screenPosition, timestamp, modifiers);
        }
        else
        {
            MouseButton(window, position, screenPosition, MewUI.MouseButton.Left, isDown: true,
                leftDown: true, rightDown: false, middleDown: false, clickCount: 1, modifiers, PointerType.Mouse);
        }
    }

    /// <summary>Reports a touch or pen contact moving, or a pen hovering in range.</summary>
    internal static void PointerMove(Window window, int pointerId, PointerType pointerType, Point position, Point screenPosition, long timestamp, ModifierKeys modifiers)
    {
        if (TouchInputGate.IsSupported)
        {
            window.PointerGestures.Move(pointerId, pointerType, position, screenPosition, timestamp, modifiers);
        }
        else
        {
            MouseMove(window, position, screenPosition, leftDown: window.HasMouseCapture, rightDown: false,
                middleDown: false, modifiers, PointerType.Mouse);
        }
    }

    /// <summary>Reports a touch or pen contact lifting.</summary>
    internal static void PointerUp(Window window, int pointerId, PointerType pointerType, Point position, Point screenPosition, long timestamp, ModifierKeys modifiers)
    {
        if (TouchInputGate.IsSupported)
        {
            window.PointerGestures.Up(pointerId, pointerType, position, screenPosition, timestamp, modifiers);
        }
        else
        {
            MouseButton(window, position, screenPosition, MewUI.MouseButton.Left, isDown: false,
                leftDown: false, rightDown: false, middleDown: false, clickCount: 1, modifiers, PointerType.Mouse);
        }
    }

    /// <summary>Reports a touch or pen contact the platform took away before it lifted.</summary>
    internal static void PointerCancel(Window window, int pointerId)
    {
        if (TouchInputGate.IsSupported)
        {
            window.PointerGestures.Cancel(pointerId);
        }
        else
        {
            PointerCancel(window);
        }
    }

    /// <summary>
    /// The element mouse-over follows for the element under the pointer: during an element capture only the
    /// captured element and its descendants count, so a drag lights up nothing it passes over.
    /// </summary>
    internal static UIElement? MouseOverTarget(Window window, UIElement? actualHit)
    {
        var captured = window.CapturedElement;
        if (captured == null || actualHit == null)
        {
            return actualHit;
        }

        return ReferenceEquals(actualHit, captured) || captured.IsAncestorOf(actualHit) ? actualHit : null;
    }

    // Delivers events to the captured element regardless of pointer position. Callers that need
    // the true element under the pointer (mouse-over state, focus/popup-close policy) should call
    // window.HitTest directly instead, since capture must not affect those decisions.
    public static UIElement? HitTest(Window window, Point positionInWindow)
        => window.CapturedElement ?? window.HitTest(positionInWindow);

    /// <summary>
    /// Routes a mouse move to the current hit-tested element and updates mouse-over state.
    /// </summary>
    public static void MouseMove(
        Window window,
        Point positionInWindow,
        Point screenPosition,
        bool leftDown,
        bool rightDown,
        bool middleDown,
        ModifierKeys modifiers = ModifierKeys.None)
        => MouseMove(window, positionInWindow, screenPosition, leftDown, rightDown, middleDown, modifiers, PointerType.Mouse);

    internal static void MouseMove(
        Window window,
        Point positionInWindow,
        Point screenPosition,
        bool leftDown,
        bool rightDown,
        bool middleDown,
        ModifierKeys modifiers,
        PointerType pointerType)
    {
        // Popup surfaces arrange their hosted subtree in the owner's coordinate space; map the
        // surface-local position into that space once so hit tests and event positions agree
        // with element bounds everywhere downstream.
        positionInWindow = window.SurfacePointToVisualTree(positionInWindow);
        window.UpdateLastMousePosition(positionInWindow, screenPosition);
        window.NoteLastPointerType(pointerType);
        window.NotePointerState(leftDown, rightDown, middleDown, modifiers);

        // A drag in progress (or a gesture about to be promoted) consumes the move; skip normal routing.
        if (WindowDragDropRouter.OnMouseMove(window, positionInWindow, screenPosition))
        {
            return;
        }

        // Events go to the capture target, while mouse-over follows the pointer within the captured subtree only.
        var actualHit = window.HitTest(positionInWindow);
        var element = window.CapturedElement ?? actualHit;
        if (ProducesHover(pointerType))
        {
            UpdateMouseOver(window, MouseOverTarget(window, actualHit));
        }

        if (element == null)
            return;

        var input = new PointerInput(element, positionInWindow, screenPosition,
            leftDown, rightDown, middleDown, modifiers, pointerType);
        BubblePointer(window, element, ref input, wheel: false);
    }

    /// <summary>
    /// Routes a mouse button press/release to the current hit-tested element and manages focus/mouse-over state.
    /// </summary>
    public static void MouseButton(
        Window window,
        Point positionInWindow,
        Point screenPosition,
        MouseButton button,
        bool isDown,
        bool leftDown,
        bool rightDown,
        bool middleDown,
        int clickCount,
        ModifierKeys modifiers = ModifierKeys.None)
        => MouseButton(window, positionInWindow, screenPosition, button, isDown, leftDown, rightDown, middleDown,
            clickCount, modifiers, PointerType.Mouse);

    internal static void MouseButton(
        Window window,
        Point positionInWindow,
        Point screenPosition,
        MouseButton button,
        bool isDown,
        bool leftDown,
        bool rightDown,
        bool middleDown,
        int clickCount,
        ModifierKeys modifiers,
        PointerType pointerType)
    {
        positionInWindow = window.SurfacePointToVisualTree(positionInWindow);
        window.UpdateLastMousePosition(positionInWindow, screenPosition);
        window.NoteLastPointerType(pointerType);
        window.NotePointerState(leftDown, rightDown, middleDown, modifiers);

        // Focus and popup-close policy must react to the real element under the pointer, not the
        // capture target, so clicking elsewhere while capture is active does not re-focus/keep-open
        // whatever currently holds capture.
        var actualHit = window.HitTest(positionInWindow);
        var element = window.CapturedElement ?? actualHit;
        if (isDown)
        {
            NoteInput(window, actualHit, fromKeyboard: false);
            window.AccessKeyManager.OnPointerDown();
            window.OnAfterMouseDownHitTest(positionInWindow, button, actualHit);

            // Record a drag candidate before routing - gesture promotion happens on later MouseMove.
            if (button == MewUI.MouseButton.Left)
            {
                WindowDragDropRouter.OnMouseDown(window, positionInWindow, screenPosition, element);
            }
        }
        else if (button == MewUI.MouseButton.Left)
        {
            // Mouse-up on left button completes any active drag session; if so, skip normal routing.
            if (WindowDragDropRouter.OnMouseUp(window, positionInWindow, screenPosition))
            {
                return;
            }
        }

        if (ProducesHover(pointerType))
        {
            UpdateMouseOver(window, MouseOverTarget(window, actualHit));
        }
        else if (isDown)
        {
            // A finger does not hover, and whatever the mouse left lit must not stay lit under it.
            window.ClearMouseOverState();
        }

        var args = new MouseEventArgs(positionInWindow, screenPosition, button, leftDown, rightDown, middleDown, clickCount: clickCount, modifiers: modifiers)
        {
            OriginalSource = element,
            Source = element,
            PointerType = pointerType,
        };
        if (isDown)
        {
            // Close transient popups before routing the click.
            // This prevents a popup opened by the click (e.g. ContextMenu) from being immediately closed
            // by the post-bubbling close policy pass.
            // A press that closed a popup by hitting that popup's own trigger has already been spent on
            // the close; routing it on would let the trigger reopen what the press just closed.
            bool spentOnPopup = window.RequestClosePopups(PopupCloseRequest.PointerDown(actualHit, button: button));
            args.Handled = spentOnPopup;

            var heldBeforePress = window.CapturedElement;
            RaisePreviewMouseDown(window, args);
            if (window.IsClosed)
            {
                return;
            }

            if (args.Handled && !spentOnPopup)
            {
                return;
            }

            // A handler cannot hand a press that closed a popup back to the popup's trigger.
            args.Handled = spentOnPopup;

            if (actualHit?.Focusable == true)
            {
                // Mouse click expresses a precise location; skip GetDefaultFocusTarget redirection
                // so focus lands where the user clicked, not on some off-screen "default" child.
                window.FocusManager.SetFocus(actualHit, resolveDefault: false);
            }
            else
            {
                // WPF-like: focus the nearest focusable ancestor instead of requiring the leaf hit-test target
                // to be focusable (e.g. clicking a Label inside a focusable control should focus the control).
                UIElement? focusTarget = null;
                for (var current = actualHit; current != null; current = GetInputBubbleParent(window, current))
                {
                    if (current.Focusable)
                    {
                        focusTarget = current;
                        break;
                    }
                }

                if (focusTarget == null)
                {
                    if (button is MewUI.MouseButton.Left)
                    {
                        window.FocusManager.ClearFocus();
                    }
                }
                else
                {
                    window.FocusManager.SetFocus(focusTarget, resolveDefault: false);
                }
            }

            for (var current = element; current != null && !args.Handled; current = GetInputBubbleParent(window, current))
            {
                args.Source = current;
                current.RaiseMouseDown(args);
            }

            // A handler that ran a modal loop may have closed this window; the rest of the press belongs to a live window.
            if (window.IsClosed)
            {
                return;
            }

            if (clickCount == 2)
            {
                args = new MouseEventArgs(positionInWindow, screenPosition, button, leftDown, rightDown, middleDown, clickCount: 2, modifiers: modifiers)
                {
                    OriginalSource = element,
                    Source = element,
                    PointerType = pointerType,
                };
                for (var current = element; current != null && !args.Handled; current = GetInputBubbleParent(window, current))
                {
                    args.Source = current;
                    current.RaiseMouseDoubleClick(args);
                }

                if (window.IsClosed)
                {
                    return;
                }
            }

            if (window.CapturedElement != null && !ReferenceEquals(window.CapturedElement, heldBeforePress))
            {
                window.NotePressCapture(button);
            }
        }
        else
        {
            var heldBeforeRelease = window.CapturedElement;
            RaisePreviewMouseUp(window, args);
            for (var current = element; current != null && !args.Handled; current = GetInputBubbleParent(window, current))
            {
                args.Source = current;
                current.RaiseMouseUp(args);
            }

            // A click handler that ran a modal loop may have closed this window; its capture and hover are already torn down.
            if (window.IsClosed)
            {
                return;
            }

            // A capture taken while this button's press was routed ends with its release, even when the holder kept it.
            window.EndPressCapture(button, heldBeforeRelease);
            if (ProducesHover(pointerType))
            {
                UpdateMouseOver(window, MouseOverTarget(window, actualHit));
            }

            window.RequerySuggested();
        }
    }

    private static void NoteInput(Window window, UIElement? target, bool fromKeyboard)
    {
        window.FocusManager.NoteInput(fromKeyboard);

        // A popup surface routes its own input, while its content takes the focus in the owner window.
        if (target?.FindVisualRoot() is Window root && !ReferenceEquals(root, window))
        {
            root.FocusManager.NoteInput(fromKeyboard);
        }
    }

    private static void RaisePreviewMouseDown(Window window, MouseEventArgs args)
    {
        window.RaisePreviewMouseDown(args);

        // A dialog living in this window's surface is not the routed window, so it would never see the preview.
        for (var dialog = window.ActiveInSurfaceDialog; dialog != null && !args.Handled; dialog = dialog.ActiveInSurfaceDialog)
        {
            dialog.RaisePreviewMouseDown(args);
        }
    }

    private static void RaisePreviewMouseUp(Window window, MouseEventArgs args)
    {
        window.RaisePreviewMouseUp(args);
        for (var dialog = window.ActiveInSurfaceDialog; dialog != null && !args.Handled; dialog = dialog.ActiveInSurfaceDialog)
        {
            dialog.RaisePreviewMouseUp(args);
        }
    }

    /// <summary>
    /// Routes a mouse wheel event by bubbling from the hit-tested element to the root until handled.
    /// <para><paramref name="delta"/> is in notches. +Y = scroll up, +X = scroll left.
    /// Fractional values represent sub-notch (trackpad / high-res) input.</para>
    /// </summary>
    public static void MouseWheel(
        Window window,
        Point positionInWindow,
        Point screenPosition,
        Vector delta,
        bool leftDown = false,
        bool rightDown = false,
        bool middleDown = false,
        ModifierKeys modifiers = ModifierKeys.None)
        => MouseWheel(window, positionInWindow, screenPosition, delta, leftDown, rightDown, middleDown, modifiers,
            routeFrom: null);

    /// <summary>
    /// Routes wheel movement, starting the bubble at <paramref name="routeFrom"/> instead of the element
    /// under the point, and returns the element that handled it.
    /// </summary>
    internal static UIElement? MouseWheel(
        Window window,
        Point positionInWindow,
        Point screenPosition,
        Vector delta,
        bool leftDown,
        bool rightDown,
        bool middleDown,
        ModifierKeys modifiers,
        UIElement? routeFrom)
    {
        positionInWindow = window.SurfacePointToVisualTree(positionInWindow);
        window.UpdateLastMousePosition(positionInWindow, screenPosition);

        var element = routeFrom ?? window.HitTest(positionInWindow);
        if (element == null)
            return null;

        var input = new PointerInput(element, positionInWindow, screenPosition,
            leftDown, rightDown, middleDown, modifiers, PointerType.Mouse, delta);
        return BubblePointer(window, element, ref input, wheel: true);
    }

    private static UIElement? BubblePointer(Window window, UIElement element, ref PointerInput input, bool wheel)
    {
        for (var current = element; current != null; current = GetInputBubbleParent(window, current))
        {
            input.SetSource(current);
            if (wheel)
                current.RaiseMouseWheel(ref input);
            else
                current.RaiseMouseMove(ref input);

            if (input.Handled)
                return current;
        }

        return null;
    }

    /// <summary>
    /// Routes a KeyDown event by bubbling from the focused element to the root until handled.
    /// </summary>
    public static void KeyDown(Window window, KeyEventArgs args)
    {
        // Esc cancels an active drag before any normal key routing.
        if (WindowDragDropRouter.IsActive && args.Key == Key.Escape)
        {
            WindowDragDropRouter.CancelActive();
            args.Handled = true;
            return;
        }

        // A modifier on its own carries no key and is no sign of keyboard navigation.
        if (args.Key != Key.None || args.KeySymbol != null)
        {
            NoteInput(window, window.FocusManager.FocusedElement, fromKeyboard: true);
        }

        if (InputMapResolver.TryContinueKeySequence(window, args))
        {
            return;
        }

        // A dialog living in this window's surface is not the routed window, so it would never see
        // the preview it relies on for Escape and default-button handling.
        window.ActiveInSurfaceDialog?.RaisePreviewKeyDown(args);

        // A preview handler can have moved the focus.
        args.OriginalSource = ResolveKeyRoutingStart(window);
        for (var current = args.OriginalSource; current != null && !args.Handled; current = GetInputBubbleParent(window, current))
        {
            current.RaiseKeyDown(args);
        }

        // A key handler can close the window from inside a modal loop; its input map no longer applies.
        if (window.IsClosed)
        {
            return;
        }

        // Input-map dispatch runs after bubbling so a focused control's non-command key handling
        // keeps priority. Semantic shortcuts have a single resolution path through InputMap.
        if (!args.Handled)
        {
            InputMapResolver.TryDispatchKeyDown(window, args);
        }
    }

    /// <summary>
    /// Routes a KeyUp event by bubbling from the focused element to the root until handled.
    /// </summary>
    public static void KeyUp(Window window, KeyEventArgs args)
    {
        args.OriginalSource = ResolveKeyRoutingStart(window);
        for (var current = args.OriginalSource; current != null && !args.Handled; current = GetInputBubbleParent(window, current))
        {
            current.RaiseKeyUp(args);
        }
    }

    /// <summary>
    /// Delivers committed text: the window preview first, then the focused text input client unless handled.
    /// </summary>
    public static void TextInput(Window window, TextInputEventArgs args)
    {
        window.RaisePreviewTextInput(args);
        if (!args.Handled && window.FocusManager.FocusedElement is ITextInputClient client)
        {
            client.HandleTextInput(args);
        }
    }

    internal static UIElement ResolveKeyRoutingStart(Window window)
    {
        // A detached (stale) focused element counts as unfocused but is not cleared here:
        // tab navigation anchors off it and virtualization detaches containers routinely.
        var focused = window.FocusManager.FocusedElement;
        if (focused != null && !ReferenceEquals(focused.FindVisualRoot(), window))
        {
            focused = null;
        }

        return focused ?? window;
    }
}
