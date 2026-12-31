using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace GiftPinball
{
    internal sealed class TableGrade : ShaderEffect
    {
        public static readonly DependencyProperty InputProperty =
            RegisterPixelShaderSamplerProperty(nameof(Input), typeof(TableGrade), 0);

        public static readonly DependencyProperty TexelProperty =
            DependencyProperty.Register(nameof(Texel), typeof(Point), typeof(TableGrade),
                new UIPropertyMetadata(new Point(1.0 / 960, 1.0 / 640), PixelShaderConstantCallback(0)));

        public TableGrade()
        {
            PixelShader = new PixelShader
            {
                UriSource = new Uri("/GiftPinball;component/TableGrade.ps", UriKind.Relative),
                ShaderRenderMode = ShaderRenderMode.HardwareOnly
            };
            UpdateShaderValue(InputProperty);
            UpdateShaderValue(TexelProperty);
        }

        public Brush Input
        {
            get => (Brush)GetValue(InputProperty);
            set => SetValue(InputProperty, value);
        }

        public Point Texel
        {
            get => (Point)GetValue(TexelProperty);
            set => SetValue(TexelProperty, value);
        }
    }
}

