// Compile-only declarations of the game's Noesis UI types (see Noesis.NoesisGUI.csproj): no behaviour, every body throws.
// Base classes and enum values follow the game's Noesis.NoesisGUI.dll (Sea Power 0.9.3), because Keel bakes enum values in.
namespace Noesis
{
    public class BaseComponent
    {
        // Noesis compares wrapped native objects with these operators; declaring them keeps Keel's == calls the same as the game's.
        public static bool operator ==(BaseComponent a, BaseComponent b) => throw null;
        public static bool operator !=(BaseComponent a, BaseComponent b) => throw null;
    }

    public class EventArgs { }
    public class RoutedEventArgs : EventArgs { }
    public class SelectionChangedEventArgs : RoutedEventArgs { }
    public class RoutedPropertyChangedEventArgs<T> : RoutedEventArgs { }

    public delegate void RoutedEventHandler(object sender, RoutedEventArgs args);
    public delegate void SelectionChangedEventHandler(object sender, SelectionChangedEventArgs args);
    public delegate void RoutedPropertyChangedEventHandler<T>(object sender, RoutedPropertyChangedEventArgs<T> e);

    public enum Orientation { Horizontal = 0, Vertical = 1 }
    public enum ScrollBarVisibility { Disabled = 0, Auto = 1, Hidden = 2, Visible = 3 }
    public enum TextWrapping { NoWrap = 0, Wrap = 1, WrapWithOverflow = 2 }
    public enum HorizontalAlignment { Left = 0, Center = 1, Right = 2, Stretch = 3 }
    public enum VerticalAlignment { Top = 0, Center = 1, Bottom = 2, Stretch = 3 }
    public enum GridUnitType { Auto = 0, Pixel = 1, Star = 2 }

    public struct Thickness
    {
        public Thickness(float left, float top, float right, float bottom) => throw null;
    }

    public struct GridLength
    {
        public GridLength(float value) => throw null;
        public GridLength(float value, GridUnitType type) => throw null;
    }

    public class DispatcherObject : BaseComponent { }
    public class DependencyObject : DispatcherObject { }
    public class Freezable : DependencyObject { }
    public class Animatable : Freezable { }
    public class Brush : Animatable { }
    public class Style : BaseComponent { }
    public class Visual : DependencyObject { }

    public class UIElement : Visual
    {
        public bool IsEnabled { get => throw null; set => throw null; }
        public float Opacity { get => throw null; set => throw null; }
    }

    public class FrameworkElement : UIElement
    {
        public event RoutedEventHandler Loaded;
        public object Tag { get => throw null; set => throw null; }
        public Thickness Margin { get => throw null; set => throw null; }
        public Style Style { get => throw null; set => throw null; }
        public object ToolTip { get => throw null; set => throw null; }
        public float MinWidth { get => throw null; set => throw null; }
        public HorizontalAlignment HorizontalAlignment { get => throw null; set => throw null; }
        public VerticalAlignment VerticalAlignment { get => throw null; set => throw null; }
        public object TryFindResource(object key) => throw null;
    }

    public class Control : FrameworkElement
    {
        public Brush Foreground { get => throw null; set => throw null; }
    }

    public class ContentControl : Control
    {
        public object Content { get => throw null; set => throw null; }
    }

    public class HeaderedContentControl : ContentControl
    {
        public object Header { get => throw null; set => throw null; }
    }

    public class TabItem : HeaderedContentControl { }

    public class ScrollViewer : ContentControl
    {
        public ScrollBarVisibility VerticalScrollBarVisibility { get => throw null; set => throw null; }
    }

    public class ButtonBase : ContentControl
    {
        public event RoutedEventHandler Click;
    }

    public class ToggleButton : ButtonBase
    {
        public bool? IsChecked { get => throw null; set => throw null; }
    }

    public class CheckBox : ToggleButton { }

    public class ItemsControl : Control
    {
        public ItemCollection Items => throw null;
    }

    public class Selector : ItemsControl
    {
        public int SelectedIndex { get => throw null; set => throw null; }
        public event SelectionChangedEventHandler SelectionChanged;
    }

    public class TabControl : Selector { }
    public class ComboBox : Selector { }

    public class RangeBase : Control
    {
        public float Minimum { get => throw null; set => throw null; }
        public float Maximum { get => throw null; set => throw null; }
        public float Value { get => throw null; set => throw null; }
        public event RoutedPropertyChangedEventHandler<float> ValueChanged;
    }

    public class Slider : RangeBase
    {
        public float TickFrequency { get => throw null; set => throw null; }
        public bool IsSnapToTickEnabled { get => throw null; set => throw null; }
    }

    public class TextBlock : FrameworkElement
    {
        public string Text { get => throw null; set => throw null; }
        public float FontSize { get => throw null; set => throw null; }
        public Brush Foreground { get => throw null; set => throw null; }
        public TextWrapping TextWrapping { get => throw null; set => throw null; }
    }

    public class Panel : FrameworkElement
    {
        public UIElementCollection Children => throw null;
    }

    public class StackPanel : Panel
    {
        public Orientation Orientation { get => throw null; set => throw null; }
    }

    public class Grid : Panel
    {
        public ColumnDefinitionCollection ColumnDefinitions => throw null;
        public static void SetColumn(DependencyObject element, int value) => throw null;
    }

    public class DefinitionBase : FrameworkElement { }

    public class ColumnDefinition : DefinitionBase
    {
        public GridLength Width { get => throw null; set => throw null; }
    }

    public class ItemCollection : BaseComponent
    {
        public int Add(object item) => throw null;
        public Enumerator GetEnumerator() => throw null;

        public struct Enumerator
        {
            public object Current => throw null;
            public bool MoveNext() => throw null;
        }
    }

    public class BaseUICollection : BaseComponent { }

    public class UICollection<T> : BaseUICollection
    {
        public void Add(T item) => throw null;
    }

    public class UIElementCollection : UICollection<UIElement> { }
    public class ColumnDefinitionCollection : UICollection<ColumnDefinition> { }

    public static class VisualTreeHelper
    {
        public static int GetChildrenCount(DependencyObject reference) => throw null;
        public static DependencyObject GetChild(DependencyObject reference, int childIndex) => throw null;
    }
}
