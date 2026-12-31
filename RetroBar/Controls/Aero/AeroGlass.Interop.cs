#nullable enable
using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace RetroBar.Controls.Aero
{
    internal sealed partial class AeroGlassHost
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("dcomp.dll", ExactSpelling = true)]
        private static extern int DCompositionCreateDevice3(nint renderingDevice, in Guid iid,
            out IDCompositionDesktopDevice device);

        // SDK dcomp.h. ComImport needs the inherited IDCompositionDevice2 members
        // declared on both interfaces. Stop after the last method used on each.
        // Preserve HRESULT for Commit and SetRoot so teardown can be best-effort.
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("5F4633FE-1E08-4CB8-8C75-CE24333F5602")]
        private interface IDCompositionDesktopDevice
        {
            [PreserveSig] int Commit();
            void WaitForCommitCompletion();
            void GetFrameStatistics(nint statistics);
            IDCompositionVisual2 CreateVisual();
            nint CreateSurfaceFactory(nint renderingDevice);
            nint CreateSurface(uint width, uint height, uint format, uint alphaMode);
            nint CreateVirtualSurface(uint width, uint height, uint format, uint alphaMode);
            nint CreateTranslateTransform();
            nint CreateScaleTransform();
            nint CreateRotateTransform();
            nint CreateSkewTransform();
            nint CreateMatrixTransform();
            nint CreateTransformGroup(nint transforms, uint count);
            nint CreateTranslateTransform3D();
            nint CreateScaleTransform3D();
            nint CreateRotateTransform3D();
            nint CreateMatrixTransform3D();
            nint CreateTransform3DGroup(nint transforms, uint count);
            nint CreateEffectGroup();
            nint CreateRectangleClip();
            nint CreateAnimation();

            IDCompositionTarget CreateTargetForHwnd(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool topmost);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0987CB06-F916-48BF-8D35-CE7641781BD9")]
        private interface IDCompositionDevice3
        {
            [PreserveSig] int Commit();
            void WaitForCommitCompletion();
            void GetFrameStatistics(nint statistics);
            IDCompositionVisual2 CreateVisual();
            nint CreateSurfaceFactory(nint renderingDevice);
            nint CreateSurface(uint width, uint height, uint format, uint alphaMode);
            nint CreateVirtualSurface(uint width, uint height, uint format, uint alphaMode);
            nint CreateTranslateTransform();
            nint CreateScaleTransform();
            nint CreateRotateTransform();
            nint CreateSkewTransform();
            nint CreateMatrixTransform();
            nint CreateTransformGroup(nint transforms, uint count);
            nint CreateTranslateTransform3D();
            nint CreateScaleTransform3D();
            nint CreateRotateTransform3D();
            nint CreateMatrixTransform3D();
            nint CreateTransform3DGroup(nint transforms, uint count);
            nint CreateEffectGroup();
            nint CreateRectangleClip();
            nint CreateAnimation();

            nint CreateGaussianBlurEffect();
            nint CreateBrightnessEffect();
            nint CreateColorMatrixEffect();
            nint CreateShadowEffect();
            nint CreateHueRotationEffect();
            nint CreateSaturationEffect();
            nint CreateTurbulenceEffect();
            nint CreateLinearTransferEffect();
            nint CreateTableTransferEffect();
            nint CreateCompositeEffect();
            nint CreateBlendEffect();
            nint CreateArithmeticCompositeEffect();
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("EACDD04C-117E-4E17-88F4-D1B12B0E3D89")]
        private interface IDCompositionTarget
        {
            [PreserveSig] int SetRoot(IDCompositionVisual? visual);
        }

        // In the MSVC ABI each overload set appears in reverse declaration order.
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("4D93059D-097B-4651-9A60-F0F25116E2F3")]
        private interface IDCompositionVisual
        {
            void SetOffsetXAnimation(nint animation);
            void SetOffsetX(float offset);
            void SetOffsetYAnimation(nint animation);
            void SetOffsetY(float offset);
            void SetTransform(nint transform);
            void SetTransformMatrix(in Matrix3x2 transform);
            void SetTransformParent(IDCompositionVisual? parent);
            void SetEffect(nint effect);
            void SetBitmapInterpolationMode(uint mode);
            void SetBorderMode(uint mode);
            void SetClipObject(nint clip);
            void SetClip(in ClipRect rect);
            void SetContent([MarshalAs(UnmanagedType.IUnknown)] object? content);
            void AddVisual(IDCompositionVisual child, [MarshalAs(UnmanagedType.Bool)] bool insertAbove,
                IDCompositionVisual? referenceVisual);
            void RemoveVisual(IDCompositionVisual child);
            void RemoveAllVisuals();
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("E8DE1639-4331-4B26-BC5F-6A321D347A85")]
        private interface IDCompositionVisual2 : IDCompositionVisual { }

        [StructLayout(LayoutKind.Sequential)]
        private readonly record struct ClipRect(float Left, float Top, float Right, float Bottom);

        // On Windows 10 1809 the factory can succeed but the RCW's subsequent
        // QueryInterface for the concrete effect can fail with E_NOINTERFACE.
        // Keep the interface returned by the factory and use its SDK vtable directly.
        private enum BorderMode { Soft, Hard }
        private enum AlphaMode { Premultiplied = 1, Straight = 2 }
        private delegate int SetInput(nint self, uint index, nint input, uint flags);
        private delegate int SetDeviation(nint self, float value);
        private delegate int SetBorder(nint self, BorderMode mode);
        private delegate int SetCoefficients(nint self, in Vector4 coefficients);
        private delegate int SetMatrix(nint self, in AeroColor.ColorMatrix matrix);
        private delegate int SetAlpha(nint self, AlphaMode mode);

        [StructLayout(LayoutKind.Sequential)]
        private readonly struct FilterMethods
        {
            private readonly nint _queryInterface, _addRef, _release;
            internal readonly SetInput SetInput;
        }

        [StructLayout(LayoutKind.Sequential)]
        private readonly struct GaussianBlurMethods
        {
            private readonly FilterMethods _filter;
            private readonly nint _setDeviationAnimation;
            internal readonly SetDeviation SetStandardDeviation;
            internal readonly SetBorder SetBorderMode;
        }

        [StructLayout(LayoutKind.Sequential)]
        private readonly struct ArithmeticCompositeMethods
        {
            internal readonly FilterMethods Filter;
            internal readonly SetCoefficients SetCoefficients;
        }

        [StructLayout(LayoutKind.Sequential)]
        private readonly struct ColorMatrixMethods
        {
            internal readonly FilterMethods Filter;
            internal readonly SetMatrix SetMatrix;
            private readonly nint _setElementAnimation, _setElement;
            internal readonly SetAlpha SetAlphaMode;
        }

        // Private DWM ABI, see ADeltaX, "DWM Thumbnail/VirtualDesktop IDCompositionVisual example".
        // The low five flags and the packed structure follow DWM_THUMBNAIL_PROPERTIES in dwmapi.h.
        private const int SharedVisualFlags = 2;
        private const int AllThumbnailProperties = 0x1f;
        private const int SharedVisualProperty = 0x04000000;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct ThumbnailProperties
        {
            internal int Flags;
            internal Bounds Destination, Source;
            internal byte Opacity;
            internal int Visible, ClientOnly;
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("dwmapi.dll", EntryPoint = "#147", ExactSpelling = true)]
        private static extern int DwmpCreateSharedThumbnailVisual(nint destination, nint source, int flags,
            ref ThumbnailProperties properties, IDCompositionDesktopDevice device,
            out IDCompositionVisual visual, out nint thumbnail);
    }
}
