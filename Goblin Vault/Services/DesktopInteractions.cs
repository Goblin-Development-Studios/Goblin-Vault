namespace Goblin_Vault.Services;

internal static class DesktopInteractions
{
    public static void Configure()
    {
#if WINDOWS
        Microsoft.Maui.Handlers.ToolbarHandler.Mapper.AppendToMapping("HideEmptyOverflow", (handler, _) => {
            var toolbar = handler.PlatformView;
            void UpdateOverflow() => toolbar.OverflowButtonVisibility =
                toolbar.PrimaryCommands.Count == 0 && toolbar.SecondaryCommands.Count == 0
                    ? Microsoft.UI.Xaml.Controls.CommandBarOverflowButtonVisibility.Collapsed
                    : Microsoft.UI.Xaml.Controls.CommandBarOverflowButtonVisibility.Auto;
            // A custom title view can leave WinUI's empty overflow button visible.
            // Keep real toolbar commands accessible if a page adds any later.
            toolbar.PrimaryCommands.VectorChanged += (_, _) => UpdateOverflow();
            toolbar.SecondaryCommands.VectorChanged += (_, _) => UpdateOverflow();
            UpdateOverflow();
        });
        Microsoft.Maui.Handlers.ViewHandler.ViewMapper.AppendToMapping("ClickCursor", (handler, view) => {
            if (view is Button or ImageButton or Picker or DatePicker or TimePicker or Switch or CheckBox or Slider
                && handler.PlatformView is Microsoft.UI.Xaml.Controls.Control control)
                UseHandCursor(control);
        });
        Microsoft.Maui.Handlers.ViewHandler.ViewMapper.AppendToMapping(nameof(IView.IsEnabled), (handler, view) => {
            if (view is Button or ImageButton or Picker or DatePicker or TimePicker or Switch or CheckBox or Slider
                && handler.PlatformView is Microsoft.UI.Xaml.Controls.Control { IsLoaded: true } control)
                CursorProperty.SetValue(control, view.IsEnabled && control.IsEnabled ? Hand : Arrow);
        });
        // Includes native navigation back buttons, picker options and dialog buttons.
        Microsoft.Maui.Handlers.WindowHandler.Mapper.AppendToMapping("NativeClickCursors", (handler, _) => {
            if (handler.PlatformView is Microsoft.UI.Xaml.Window window && window.Content is Microsoft.UI.Xaml.UIElement root)
                root.AddHandler(Microsoft.UI.Xaml.UIElement.PointerEnteredEvent,
                    new Microsoft.UI.Xaml.Input.PointerEventHandler((_, args) => {
                        for (var node = args.OriginalSource as Microsoft.UI.Xaml.DependencyObject; node is not null;
                             node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
                        {
                            if (node is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase
                                or Microsoft.UI.Xaml.Controls.Primitives.SelectorItem
                                or Microsoft.UI.Xaml.Controls.MenuFlyoutItem)
                            { UseHandCursor((Microsoft.UI.Xaml.Controls.Control)node); break; }
                            // Preserve the text cursor inside editable fields.
                            if (node is Microsoft.UI.Xaml.Controls.TextBox or Microsoft.UI.Xaml.Controls.PasswordBox) break;
                        }
                    }), true);
        });
#endif
    }

#if WINDOWS
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Microsoft.UI.Xaml.Controls.Control, object> Attached = new();
    // WinUI exposes its per-element cursor as protected. Set it on the existing
    // native control so pointer exit, child controls and other windows retain
    // their own cursors; don't replace the global Windows cursor.
    private static readonly System.Reflection.PropertyInfo CursorProperty = typeof(Microsoft.UI.Xaml.UIElement)
        .GetProperty("ProtectedCursor", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
    private static readonly Microsoft.UI.Input.InputCursor Hand = Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Hand);
    private static readonly Microsoft.UI.Input.InputCursor Arrow = Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Arrow);

    public static void UseHandCursor(Microsoft.UI.Xaml.Controls.Control control)
    {
        if (Attached.TryGetValue(control, out _)) return;
        Attached.Add(control, new object());
        void Update() => CursorProperty.SetValue(control, control.IsEnabled ? Hand : Arrow);
        control.Loaded += (_, _) => Update();
        control.IsEnabledChanged += (_, args) => CursorProperty.SetValue(control, args.NewValue is true ? Hand : Arrow);
        if (control.IsLoaded) Update();
    }
#endif
}
