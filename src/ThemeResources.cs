using System;
using System.Windows;
using System.Windows.Markup;

namespace TelaControl
{
    public static class ThemeResources
    {
        public static ResourceDictionary BuildDarkTheme()
        {
            const string xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>

    <SolidColorBrush x:Key='BgWindow' Color='#0B1120'/>
    <SolidColorBrush x:Key='BgCard' Color='#111A2E'/>
    <SolidColorBrush x:Key='BgCardHover' Color='#172440'/>
    <SolidColorBrush x:Key='BgInput' Color='#0F172A'/>
    <SolidColorBrush x:Key='BorderSubtle' Color='#1E293B'/>
    <SolidColorBrush x:Key='BorderAccent' Color='#38BDF8'/>
    <SolidColorBrush x:Key='TextPrimary' Color='#F1F5F9'/>
    <SolidColorBrush x:Key='TextSecondary' Color='#94A3B8'/>
    <SolidColorBrush x:Key='AccentBlue' Color='#38BDF8'/>
    <SolidColorBrush x:Key='AccentBlueHover' Color='#0EA5E9'/>

    <!-- Modern Button -->
    <Style x:Key='SecondaryButton' TargetType='Button'>
        <Setter Property='Background' Value='#17223B'/>
        <Setter Property='Foreground' Value='#E2E8F0'/>
        <Setter Property='BorderBrush' Value='#263554'/>
        <Setter Property='BorderThickness' Value='1'/>
        <Setter Property='Padding' Value='12,7'/>
        <Setter Property='FontSize' Value='12.5'/>
        <Setter Property='FontWeight' Value='SemiBold'/>
        <Setter Property='Cursor' Value='Hand'/>
        <Setter Property='Template'>
            <Setter.Value>
                <ControlTemplate TargetType='Button'>
                    <Border x:Name='bd'
                            Background='{TemplateBinding Background}'
                            BorderBrush='{TemplateBinding BorderBrush}'
                            BorderThickness='{TemplateBinding BorderThickness}'
                            CornerRadius='8'
                            Padding='{TemplateBinding Padding}'>
                        <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property='IsMouseOver' Value='True'>
                            <Setter TargetName='bd' Property='Background' Value='#1E2D4D'/>
                            <Setter TargetName='bd' Property='BorderBrush' Value='#38BDF8'/>
                        </Trigger>
                        <Trigger Property='IsPressed' Value='True'>
                            <Setter TargetName='bd' Property='Background' Value='#13203A'/>
                        </Trigger>
                        <Trigger Property='IsEnabled' Value='False'>
                            <Setter Property='Opacity' Value='0.45'/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key='PrimaryButton' TargetType='Button' BasedOn='{StaticResource SecondaryButton}'>
        <Setter Property='Background' Value='#0284C7'/>
        <Setter Property='Foreground' Value='#FFFFFF'/>
        <Setter Property='BorderBrush' Value='#38BDF8'/>
        <Setter Property='Padding' Value='14,9'/>
        <Setter Property='Template'>
            <Setter.Value>
                <ControlTemplate TargetType='Button'>
                    <Border x:Name='bd'
                            Background='{TemplateBinding Background}'
                            BorderBrush='{TemplateBinding BorderBrush}'
                            BorderThickness='{TemplateBinding BorderThickness}'
                            CornerRadius='8'
                            Padding='{TemplateBinding Padding}'>
                        <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property='IsMouseOver' Value='True'>
                            <Setter TargetName='bd' Property='Background' Value='#0EA5E9'/>
                        </Trigger>
                        <Trigger Property='IsPressed' Value='True'>
                            <Setter TargetName='bd' Property='Background' Value='#0369A1'/>
                        </Trigger>
                        <Trigger Property='IsEnabled' Value='False'>
                            <Setter Property='Opacity' Value='0.45'/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key='DangerButton' TargetType='Button' BasedOn='{StaticResource SecondaryButton}'>
        <Setter Property='Background' Value='#2A1520'/>
        <Setter Property='Foreground' Value='#FDA4AF'/>
        <Setter Property='BorderBrush' Value='#881337'/>
        <Setter Property='Template'>
            <Setter.Value>
                <ControlTemplate TargetType='Button'>
                    <Border x:Name='bd'
                            Background='{TemplateBinding Background}'
                            BorderBrush='{TemplateBinding BorderBrush}'
                            BorderThickness='{TemplateBinding BorderThickness}'
                            CornerRadius='8'
                            Padding='{TemplateBinding Padding}'>
                        <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property='IsMouseOver' Value='True'>
                            <Setter TargetName='bd' Property='Background' Value='#3F192A'/>
                            <Setter TargetName='bd' Property='BorderBrush' Value='#FB7185'/>
                        </Trigger>
                        <Trigger Property='IsEnabled' Value='False'>
                            <Setter Property='Opacity' Value='0.45'/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key='SuccessButton' TargetType='Button' BasedOn='{StaticResource SecondaryButton}'>
        <Setter Property='Background' Value='#0F2E23'/>
        <Setter Property='Foreground' Value='#86EFAC'/>
        <Setter Property='BorderBrush' Value='#15803D'/>
        <Setter Property='Template'>
            <Setter.Value>
                <ControlTemplate TargetType='Button'>
                    <Border x:Name='bd'
                            Background='{TemplateBinding Background}'
                            BorderBrush='{TemplateBinding BorderBrush}'
                            BorderThickness='{TemplateBinding BorderThickness}'
                            CornerRadius='8'
                            Padding='{TemplateBinding Padding}'>
                        <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property='IsMouseOver' Value='True'>
                            <Setter TargetName='bd' Property='Background' Value='#144232'/>
                            <Setter TargetName='bd' Property='BorderBrush' Value='#22C55E'/>
                        </Trigger>
                        <Trigger Property='IsPressed' Value='True'>
                            <Setter TargetName='bd' Property='Background' Value='#0C241B'/>
                        </Trigger>
                        <Trigger Property='IsEnabled' Value='False'>
                            <Setter Property='Opacity' Value='0.45'/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Modern Slider -->
    <Style TargetType='Slider'>
        <Setter Property='Foreground' Value='#38BDF8'/>
        <Setter Property='Height' Value='24'/>
        <Setter Property='IsMoveToPointEnabled' Value='True'/>
        <Setter Property='Cursor' Value='Hand'/>
        <Setter Property='Template'>
            <Setter.Value>
                <ControlTemplate TargetType='Slider'>
                    <Grid VerticalAlignment='Center'>
                        <Border Height='6' CornerRadius='3' Background='#1E293B'/>
                        <Track x:Name='PART_Track'>
                            <Track.DecreaseRepeatButton>
                                <RepeatButton Command='Slider.DecreaseLarge' Focusable='False'>
                                    <RepeatButton.Template>
                                        <ControlTemplate TargetType='RepeatButton'>
                                            <Border Height='6' CornerRadius='3,0,0,3' Background='{Binding Foreground, RelativeSource={RelativeSource AncestorType=Slider}}'/>
                                        </ControlTemplate>
                                    </RepeatButton.Template>
                                </RepeatButton>
                            </Track.DecreaseRepeatButton>
                            <Track.IncreaseRepeatButton>
                                <RepeatButton Command='Slider.IncreaseLarge' Focusable='False'>
                                    <RepeatButton.Template>
                                        <ControlTemplate TargetType='RepeatButton'>
                                            <Border Height='6' Background='Transparent'/>
                                        </ControlTemplate>
                                    </RepeatButton.Template>
                                </RepeatButton>
                            </Track.IncreaseRepeatButton>
                            <Track.Thumb>
                                <Thumb Width='16' Height='16'>
                                    <Thumb.Template>
                                        <ControlTemplate TargetType='Thumb'>
                                            <Ellipse x:Name='dot' Fill='#F8FAFC' Stroke='#38BDF8' StrokeThickness='2.5'/>
                                            <ControlTemplate.Triggers>
                                                <Trigger Property='IsMouseOver' Value='True'>
                                                    <Setter TargetName='dot' Property='Fill' Value='#FFFFFF'/>
                                                    <Setter TargetName='dot' Property='StrokeThickness' Value='3.2'/>
                                                </Trigger>
                                            </ControlTemplate.Triggers>
                                        </ControlTemplate>
                                    </Thumb.Template>
                                </Thumb>
                            </Track.Thumb>
                        </Track>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Modern CheckBox -->
    <Style TargetType='CheckBox'>
        <Setter Property='Foreground' Value='#CBD5E1'/>
        <Setter Property='FontSize' Value='12.5'/>
        <Setter Property='Cursor' Value='Hand'/>
        <Setter Property='VerticalContentAlignment' Value='Center'/>
    </Style>

    <!-- Dark ComboBox -->
    <Style TargetType='ComboBox'>
        <Setter Property='Foreground' Value='#F1F5F9'/>
        <Setter Property='Background' Value='#0F172A'/>
        <Setter Property='BorderBrush' Value='#263554'/>
        <Setter Property='BorderThickness' Value='1'/>
        <Setter Property='Padding' Value='10,7'/>
        <Setter Property='FontSize' Value='13'/>
        <Setter Property='Cursor' Value='Hand'/>
        <Setter Property='Template'>
            <Setter.Value>
                <ControlTemplate TargetType='ComboBox'>
                    <Grid>
                        <ToggleButton x:Name='ToggleButton'
                                      Focusable='False'
                                      IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'
                                      ClickMode='Press'>
                            <ToggleButton.Template>
                                <ControlTemplate TargetType='ToggleButton'>
                                    <Border x:Name='tbBorder' Background='#0F172A' BorderBrush='#263554' BorderThickness='1' CornerRadius='8'>
                                        <Grid>
                                            <Grid.ColumnDefinitions>
                                                <ColumnDefinition Width='*'/>
                                                <ColumnDefinition Width='28'/>
                                            </Grid.ColumnDefinitions>
                                            <Path Grid.Column='1' HorizontalAlignment='Center' VerticalAlignment='Center'
                                                  Data='M 0 0 L 4.5 5 L 9 0 Z' Fill='#94A3B8'/>
                                        </Grid>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property='IsMouseOver' Value='True'>
                                            <Setter TargetName='tbBorder' Property='BorderBrush' Value='#38BDF8'/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </ToggleButton.Template>
                        </ToggleButton>
                        <ContentPresenter x:Name='ContentSite'
                                          IsHitTestVisible='False'
                                          Content='{TemplateBinding SelectionBoxItem}'
                                          ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}'
                                          Margin='10,7,30,7'
                                          VerticalAlignment='Center'
                                          HorizontalAlignment='Left'/>
                        <Popup x:Name='Popup'
                               Placement='Bottom'
                               IsOpen='{TemplateBinding IsDropDownOpen}'
                               AllowsTransparency='True'
                               Focusable='False'
                               PopupAnimation='Slide'>
                            <Border Margin='0,4,0,0'
                                    MinWidth='{TemplateBinding ActualWidth}'
                                    MaxHeight='260'
                                    Background='#0F172A'
                                    BorderBrush='#334155'
                                    BorderThickness='1'
                                    CornerRadius='8'
                                    Padding='4'>
                                <ScrollViewer VerticalScrollBarVisibility='Auto'>
                                    <StackPanel IsItemsHost='True'/>
                                </ScrollViewer>
                            </Border>
                        </Popup>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType='ComboBoxItem'>
        <Setter Property='Foreground' Value='#E2E8F0'/>
        <Setter Property='Background' Value='Transparent'/>
        <Setter Property='Padding' Value='10,7'/>
        <Setter Property='Cursor' Value='Hand'/>
        <Setter Property='Template'>
            <Setter.Value>
                <ControlTemplate TargetType='ComboBoxItem'>
                    <Border x:Name='itemBd' Background='{TemplateBinding Background}' CornerRadius='6' Padding='{TemplateBinding Padding}'>
                        <ContentPresenter/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property='IsHighlighted' Value='True'>
                            <Setter TargetName='itemBd' Property='Background' Value='#1E293B'/>
                        </Trigger>
                        <Trigger Property='IsSelected' Value='True'>
                            <Setter TargetName='itemBd' Property='Background' Value='#0369A1'/>
                            <Setter Property='Foreground' Value='#FFFFFF'/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

</ResourceDictionary>
";
            return (ResourceDictionary)XamlReader.Parse(xaml);
        }
    }
}
