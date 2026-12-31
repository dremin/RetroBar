#nullable enable
using ManagedShell.Interop;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;

namespace RetroBar.Controls.Aero
{
    internal sealed partial class AeroGlassHost
    {
        internal readonly record struct Layer(nint Window, uint Process, Rect Bounds, Rect Visible);

        private sealed class LiveBand : IDisposable
        {
            private readonly Stack<object> _resources = new();
            private readonly List<Projection> _current = [];
            private readonly IDCompositionDesktopDevice _device;
            private readonly IDCompositionTarget _target;
            private readonly IDCompositionVisual _scene;
            private readonly Stack<nint> _effects = new();
            private readonly (nint Pointer, ColorMatrixMethods Methods) _matrix;
            private AeroPalette? _color;
            private double _opacity;

            // Track each object created by this band once. The Device3 cast uses the
            // same runtime callable wrapper as the desktop device.
            private T Keep<T>(T resource) where T : class
            {
                if (resource == null) throw new InvalidOperationException("No DirectComposition object");
                _resources.Push(resource);
                return resource;
            }

            private (nint Pointer, T Methods) KeepEffect<T>(nint effect) where T : struct
            {
                if (effect == 0) throw new InvalidOperationException("No DirectComposition effect");
                _effects.Push(effect);
                return (effect, Marshal.PtrToStructure<T>(Marshal.ReadIntPtr(effect)));
            }

            internal LiveBand(nint window)
            {
                try
                {
                    Check(DCompositionCreateDevice3(0, typeof(IDCompositionDesktopDevice).GUID, out var device));
                    _device = Keep(device);
                    _target = Keep(_device.CreateTargetForHwnd(window, topmost: true));
                    _scene = Keep(_device.CreateVisual());

                    var effects = (IDCompositionDevice3)_device;
                    _matrix = KeepEffect<ColorMatrixMethods>(effects.CreateColorMatrixEffect());
                    Check(_matrix.Methods.Filter.SetInput(_matrix.Pointer, 0, CreateBlur(effects), 0));
                    Check(_matrix.Methods.SetAlphaMode(_matrix.Pointer, AlphaMode.Premultiplied));
                    _scene.SetEffect(_matrix.Pointer);
                    Check(_target.SetRoot(_scene));
                }
                catch
                {
                    ReleaseResources();
                    throw;
                }
            }

            private nint CreateBlur(IDCompositionDevice3 effects)
            {
                nint Gaussian(float sigma)
                {
                    var blur = KeepEffect<GaussianBlurMethods>(effects.CreateGaussianBlurEffect());
                    Check(blur.Methods.SetStandardDeviation(blur.Pointer, sigma));
                    Check(blur.Methods.SetBorderMode(blur.Pointer, BorderMode.Hard));
                    return blur.Pointer;
                }

                // DComp changes kernels discretely near sigma 2.83. Blend responses
                // on either side to approximate Win7's sigma 3 truncated at 7px.
                var mix = KeepEffect<ArithmeticCompositeMethods>(effects.CreateArithmeticCompositeEffect());
                Check(mix.Methods.Filter.SetInput(mix.Pointer, 0, Gaussian(2.72f), 0));
                Check(mix.Methods.Filter.SetInput(mix.Pointer, 1, Gaussian(2.92f), 0));
                Check(mix.Methods.SetCoefficients(mix.Pointer, new Vector4(0, .7f, .3f, 0)));
                return mix.Pointer;
            }

            internal void Update(nint window, Rect area, IReadOnlyList<Layer> layers, AeroPalette palette, double opacity)
            {
                if (palette != _color || _opacity != opacity)
                {
                    Check(_matrix.Methods.SetMatrix(_matrix.Pointer, AeroColor.Matrix(palette, (float)opacity)));
                    _opacity = opacity;
                    _color = palette;
                }
                bool reorder = layers.Count != _current.Count;
                for (int i = 0; i < layers.Count && !reorder; ++i)
                    reorder = !_current[i].Matches(layers[i]);
                if (reorder) _scene.RemoveAllVisuals();
                for (int i = 0; i < layers.Count; i++)
                {
                    var layer = layers[i];
                    var rect = layer.Visible;
                    if (reorder)
                    {
                        // Expanding a preview often exposes just one more window.
                        // Keep the other DWM registrations alive through the commit.
                        int j = i;
                        while (j < _current.Count && !_current[j].Matches(layer)) j++;
                        if (j == _current.Count) AddProjection(window, layer);
                        if (i != j) (_current[i], _current[j]) = (_current[j], _current[i]);
                        // AddVisual(TRUE, nullptr) inserts at the bottom, in EnumWindows order.
                        _scene.AddVisual(_current[i].Crop, insertAbove: true, referenceVisual: null);
                    }
                    // DWM updates the shared thumbnail. Position and clip its parent in one commit.
                    var crop = _current[i].Crop;
                    crop.SetOffsetX((float)(layer.Bounds.X - area.X));
                    crop.SetOffsetY((float)(layer.Bounds.Y - area.Y));
                    crop.SetClip(new ClipRect(
                        (float)(rect.Left - layer.Bounds.Left), (float)(rect.Top - layer.Bounds.Top),
                        (float)(rect.Right - layer.Bounds.Left), (float)(rect.Bottom - layer.Bounds.Top)));
                }
                Check(_device.Commit());
                ReleaseLayers(layers.Count);
            }

            private void AddProjection(nint window, Layer layer)
            {
                var size = new Bounds { Right = (int)layer.Bounds.Width, Bottom = (int)layer.Bounds.Height };
                var props = new ThumbnailProperties
                {
                    Flags = AllThumbnailProperties | SharedVisualProperty,
                    Visible = 1, Opacity = 255, Source = size, Destination = size
                };
                var crop = _device.CreateVisual() ?? throw new InvalidOperationException("No DirectComposition visual");
                var projection = new Projection(layer, crop);
                _current.Add(projection);
                Check(DwmpCreateSharedThumbnailVisual(window, layer.Window, SharedVisualFlags, ref props, _device,
                    out projection.Visual, out projection.Thumbnail));
                if (projection.Visual == null || projection.Thumbnail == 0)
                    throw new InvalidOperationException("No DWM thumbnail visual");
                projection.Crop.AddVisual(projection.Visual, insertAbove: false, referenceVisual: null);
            }

            private sealed class Projection(Layer source, IDCompositionVisual crop)
            {
                internal readonly nint Window = source.Window;
                internal readonly uint Process = source.Process;
                internal readonly Size SourceSize = source.Bounds.Size;
                internal readonly IDCompositionVisual Crop = crop;
                internal IDCompositionVisual? Visual;
                internal nint Thumbnail;

                internal bool Matches(Layer layer) => Window == layer.Window && Process == layer.Process &&
                    SourceSize == layer.Bounds.Size;
            }

            private void ReleaseLayers(int keep = 0)
            {
                for (int i = _current.Count - 1; i >= keep; i--)
                {
                    var layer = _current[i];
                    if (layer.Thumbnail != 0) NativeMethods.DwmUnregisterThumbnail(layer.Thumbnail);
                    Marshal.ReleaseComObject(layer.Crop);
                    if (layer.Visual != null) Marshal.ReleaseComObject(layer.Visual);
                    _current.RemoveAt(i);
                }
            }

            private void ReleaseResources()
            {
                while (_effects.TryPop(out var effect)) Marshal.Release(effect);
                while (_resources.TryPop(out var resource)) Marshal.ReleaseComObject(resource);
            }

            public void Dispose()
            {
                if (_resources.Count == 0) return;
                _target.SetRoot(null);
                _device.Commit();
                ReleaseLayers();
                ReleaseResources();
            }
        }
    }
}
