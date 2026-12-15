using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;

namespace CommunitySDK
{
    /// <summary>
    /// The shared look of our Smart Client settings pages and overlays: page title, cards, field labels, hints,
    /// buttons drawn by us (the Smart Client's theme greys out plain WPF buttons), a segmented switch and input
    /// fields of one height.
    ///
    /// Call <see cref="Apply"/> once on the page's root (after InitializeComponent). XAML then uses the styles by
    /// key, e.g. <c>Style="{DynamicResource Sdk.Card}"</c>. Keys are strings, so this works after ILRepack has
    /// merged CommunitySDK into the plugin.
    ///
    /// Keys:
    /// <list type="bullet">
    /// <item>TextBlock: Sdk.PageTitle, Sdk.PageDescription, Sdk.CardTitle, Sdk.FieldLabel, Sdk.Hint, Sdk.Value, Sdk.Error</item>
    /// <item>Border: Sdk.Card, Sdk.ActionBar, Sdk.SegmentBar</item>
    /// <item>Button: Sdk.PrimaryButton, Sdk.DangerButton (plain buttons get the secondary look)</item>
    /// <item>RadioButton: Sdk.Segment (inside a Sdk.SegmentBar)</item>
    /// <item>Brushes: Sdk.TextBrush, Sdk.MutedBrush, Sdk.AccentBrush, Sdk.DangerBrush, Sdk.SuccessBrush, Sdk.CardBrush, Sdk.CardBorderBrush</item>
    /// </list>
    /// </summary>
    public static class SettingsTheme
    {
        public const double InputHeight = 28;

        public static readonly Brush Text = Frozen("#F2F2F2");
        public static readonly Brush Muted = Frozen("#A8A8A8");
        public static readonly Brush Accent = Frozen("#3399FF");
        public static readonly Brush Danger = Frozen("#F06A63");
        public static readonly Brush Success = Frozen("#5CC97B");
        public static readonly Brush Card = Frozen("#262626");
        public static readonly Brush CardBorder = Frozen("#3A3A3A");
        public static readonly FontFamily Font = new FontFamily("Segoe UI");

        private const string Xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <SolidColorBrush x:Key='Sdk.TextBrush' Color='#F2F2F2'/>
  <SolidColorBrush x:Key='Sdk.MutedBrush' Color='#A8A8A8'/>
  <SolidColorBrush x:Key='Sdk.AccentBrush' Color='#3399FF'/>
  <SolidColorBrush x:Key='Sdk.AccentHoverBrush' Color='#52A8FF'/>
  <SolidColorBrush x:Key='Sdk.AccentPressedBrush' Color='#2277CC'/>
  <SolidColorBrush x:Key='Sdk.DangerBrush' Color='#F06A63'/>
  <SolidColorBrush x:Key='Sdk.SuccessBrush' Color='#5CC97B'/>
  <SolidColorBrush x:Key='Sdk.CardBrush' Color='#262626'/>
  <SolidColorBrush x:Key='Sdk.CardBorderBrush' Color='#3A3A3A'/>
  <SolidColorBrush x:Key='Sdk.ControlBrush' Color='#333333'/>
  <SolidColorBrush x:Key='Sdk.ControlHoverBrush' Color='#404040'/>
  <SolidColorBrush x:Key='Sdk.ControlPressedBrush' Color='#2B2B2B'/>

  <Style x:Key='Sdk.PageTitle' TargetType='TextBlock'>
    <Setter Property='FontFamily' Value='Segoe UI'/>
    <Setter Property='FontSize' Value='20'/>
    <Setter Property='FontWeight' Value='SemiBold'/>
    <Setter Property='Foreground' Value='{StaticResource Sdk.TextBrush}'/>
  </Style>
  <Style x:Key='Sdk.PageDescription' TargetType='TextBlock'>
    <Setter Property='FontFamily' Value='Segoe UI'/>
    <Setter Property='FontSize' Value='13'/>
    <Setter Property='Foreground' Value='{StaticResource Sdk.MutedBrush}'/>
    <Setter Property='TextWrapping' Value='Wrap'/>
    <Setter Property='Margin' Value='0,4,0,16'/>
  </Style>
  <Style x:Key='Sdk.CardTitle' TargetType='TextBlock'>
    <Setter Property='FontFamily' Value='Segoe UI'/>
    <Setter Property='FontSize' Value='14'/>
    <Setter Property='FontWeight' Value='SemiBold'/>
    <Setter Property='Foreground' Value='{StaticResource Sdk.TextBrush}'/>
    <Setter Property='Margin' Value='0,0,0,12'/>
  </Style>
  <Style x:Key='Sdk.FieldLabel' TargetType='TextBlock'>
    <Setter Property='FontFamily' Value='Segoe UI'/>
    <Setter Property='FontSize' Value='12'/>
    <Setter Property='Foreground' Value='{StaticResource Sdk.MutedBrush}'/>
    <Setter Property='Margin' Value='0,0,0,5'/>
  </Style>
  <Style x:Key='Sdk.Hint' TargetType='TextBlock'>
    <Setter Property='FontFamily' Value='Segoe UI'/>
    <Setter Property='FontSize' Value='12'/>
    <Setter Property='Foreground' Value='{StaticResource Sdk.MutedBrush}'/>
    <Setter Property='TextWrapping' Value='Wrap'/>
    <Setter Property='Margin' Value='0,6,0,0'/>
  </Style>
  <Style x:Key='Sdk.Value' TargetType='TextBlock'>
    <Setter Property='FontFamily' Value='Segoe UI'/>
    <Setter Property='FontSize' Value='13'/>
    <Setter Property='Foreground' Value='{StaticResource Sdk.TextBrush}'/>
    <Setter Property='TextWrapping' Value='Wrap'/>
  </Style>
  <Style x:Key='Sdk.Error' TargetType='TextBlock' BasedOn='{StaticResource Sdk.Value}'>
    <Setter Property='Foreground' Value='{StaticResource Sdk.DangerBrush}'/>
  </Style>

  <Style x:Key='Sdk.Card' TargetType='Border'>
    <Setter Property='Background' Value='{StaticResource Sdk.CardBrush}'/>
    <Setter Property='BorderBrush' Value='{StaticResource Sdk.CardBorderBrush}'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='CornerRadius' Value='6'/>
    <Setter Property='Padding' Value='18,14,18,16'/>
    <Setter Property='Margin' Value='0,0,0,14'/>
  </Style>
  <Style x:Key='Sdk.ActionBar' TargetType='Border'>
    <Setter Property='BorderBrush' Value='{StaticResource Sdk.CardBorderBrush}'/>
    <Setter Property='BorderThickness' Value='0,1,0,0'/>
    <Setter Property='Padding' Value='24,12,24,12'/>
  </Style>
  <Style x:Key='Sdk.SegmentBar' TargetType='Border'>
    <Setter Property='Background' Value='{StaticResource Sdk.ControlBrush}'/>
    <Setter Property='BorderBrush' Value='{StaticResource Sdk.CardBorderBrush}'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='CornerRadius' Value='5'/>
    <Setter Property='Padding' Value='2'/>
    <Setter Property='HorizontalAlignment' Value='Left'/>
  </Style>

  <Style x:Key='Sdk.SecondaryButton' TargetType='Button'>
    <Setter Property='FontFamily' Value='Segoe UI'/>
    <Setter Property='FontSize' Value='13'/>
    <Setter Property='Foreground' Value='{StaticResource Sdk.TextBrush}'/>
    <Setter Property='Background' Value='{StaticResource Sdk.ControlBrush}'/>
    <Setter Property='BorderBrush' Value='{StaticResource Sdk.CardBorderBrush}'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Padding' Value='14,0,14,0'/>
    <Setter Property='MinHeight' Value='28'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='HorizontalAlignment' Value='Left'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border x:Name='Bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                  BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='4' Padding='{TemplateBinding Padding}'
                  SnapsToDevicePixels='True'>
            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' RecognizesAccessKey='True'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='Bd' Property='Background' Value='{StaticResource Sdk.ControlHoverBrush}'/>
            </Trigger>
            <Trigger Property='IsPressed' Value='True'>
              <Setter TargetName='Bd' Property='Background' Value='{StaticResource Sdk.ControlPressedBrush}'/>
            </Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'>
              <Setter TargetName='Bd' Property='BorderBrush' Value='{StaticResource Sdk.AccentBrush}'/>
            </Trigger>
            <Trigger Property='IsEnabled' Value='False'>
              <Setter Property='Opacity' Value='0.45'/>
              <Setter Property='Cursor' Value='Arrow'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='Button' BasedOn='{StaticResource Sdk.SecondaryButton}'/>
  <Style x:Key='Sdk.DangerButton' TargetType='Button' BasedOn='{StaticResource Sdk.SecondaryButton}'>
    <Setter Property='Foreground' Value='{StaticResource Sdk.DangerBrush}'/>
  </Style>
  <Style x:Key='Sdk.PrimaryButton' TargetType='Button' BasedOn='{StaticResource Sdk.SecondaryButton}'>
    <Setter Property='Foreground' Value='White'/>
    <Setter Property='FontWeight' Value='SemiBold'/>
    <Setter Property='Background' Value='{StaticResource Sdk.AccentBrush}'/>
    <Setter Property='BorderBrush' Value='{StaticResource Sdk.AccentBrush}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border x:Name='Bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                  BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='4' Padding='{TemplateBinding Padding}'
                  SnapsToDevicePixels='True'>
            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' RecognizesAccessKey='True'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='Bd' Property='Background' Value='{StaticResource Sdk.AccentHoverBrush}'/>
            </Trigger>
            <Trigger Property='IsPressed' Value='True'>
              <Setter TargetName='Bd' Property='Background' Value='{StaticResource Sdk.AccentPressedBrush}'/>
            </Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'>
              <Setter TargetName='Bd' Property='BorderBrush' Value='White'/>
            </Trigger>
            <Trigger Property='IsEnabled' Value='False'>
              <Setter Property='Opacity' Value='0.45'/>
              <Setter Property='Cursor' Value='Arrow'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key='Sdk.Segment' TargetType='RadioButton'>
    <Setter Property='FontFamily' Value='Segoe UI'/>
    <Setter Property='FontSize' Value='13'/>
    <Setter Property='Foreground' Value='{StaticResource Sdk.MutedBrush}'/>
    <Setter Property='MinWidth' Value='110'/>
    <Setter Property='Padding' Value='14,5,14,5'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='RadioButton'>
          <Border x:Name='Bd' Background='Transparent' CornerRadius='4' Padding='{TemplateBinding Padding}'>
            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='Bd' Property='Background' Value='{StaticResource Sdk.ControlHoverBrush}'/>
            </Trigger>
            <Trigger Property='IsChecked' Value='True'>
              <Setter TargetName='Bd' Property='Background' Value='{StaticResource Sdk.AccentBrush}'/>
              <Setter Property='Foreground' Value='White'/>
              <Setter Property='FontWeight' Value='SemiBold'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";

        // One per UI thread: brushes and styles belong to the thread that parsed them, and a Smart Client window
        // can have its own thread.
        [ThreadStatic] private static ResourceDictionary _shared;

        /// <summary>The parsed dictionary of the calling UI thread.</summary>
        public static ResourceDictionary Resources => _shared ?? (_shared = (ResourceDictionary)XamlReader.Parse(Xaml));

        /// <summary>
        /// Gives <paramref name="root"/> the shared styles, the font and text colour, and input fields of one height
        /// (based on the Smart Client's own styles for them, so their colours stay the Smart Client's).
        /// </summary>
        public static void Apply(FrameworkElement root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            root.Resources.MergedDictionaries.Add(Resources);
            if (root is Control c)
            {
                c.FontFamily = Font;
                c.FontSize = 13;
                c.Foreground = Text;
            }
            else
            {
                TextElement.SetFontFamily(root, Font);
                TextElement.SetFontSize(root, 13);
                TextElement.SetForeground(root, Text);
            }
            AddInputStyle(root, typeof(TextBox));
            AddInputStyle(root, typeof(PasswordBox));
            AddInputStyle(root, typeof(ComboBox));
            var check = new Style(typeof(CheckBox), root.TryFindResource(typeof(CheckBox)) as Style);
            check.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
            check.Setters.Add(new Setter(Control.ForegroundProperty, Text));
            check.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            root.Resources[typeof(CheckBox)] = check;
        }

        private static void AddInputStyle(FrameworkElement root, Type type)
        {
            var style = new Style(type, root.TryFindResource(type) as Style);
            style.Setters.Add(new Setter(FrameworkElement.HeightProperty, InputHeight));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
            style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, 0, 6, 0)));
            root.Resources[type] = style;
        }

        private static Brush Frozen(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }
    }
}
