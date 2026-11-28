Imports System.Runtime.InteropServices
Imports System.Windows
Imports System.Windows.Controls
Imports System.Windows.Interop

Namespace Services

    ''' <summary>
    ''' Applies Windows DWM attributes (immersive dark mode, Win11 Mica/Acrylic backdrop, rounded corners, border color)
    ''' and clamps WM_GETMINMAXINFO to the monitor work area so maximized custom WindowChrome windows never cover the Windows taskbar.
    ''' </summary>
    Public Module WindowChromeHelper

        Private Const DwmwaUseImmersiveDarkMode As Integer = 20
        Private Const DwmwaUseImmersiveDarkModeLegacy As Integer = 19
        Private Const DwmwaWindowCornerPreference As Integer = 33
        Private Const DwmwaBorderColor As Integer = 34
        Private Const DwmwaSystemBackdropType As Integer = 38

        Private Const DwmwcpRound As Integer = 2
        Private Const DwmsbtNone As Integer = 1
        Private Const DwmsbtTransientWindow As Integer = 3
        Private Const DwmsbtTabbedWindow As Integer = 4

        Private Const WmGetMinMaxInfo As Integer = &H24
        Private Const MonitorDefaultToNearest As Integer = 2

        <StructLayout(LayoutKind.Sequential)>
        Private Structure POINT
            Public x As Integer
            Public y As Integer
        End Structure

        <StructLayout(LayoutKind.Sequential)>
        Private Structure MINMAXINFO
            Public ptReserved As POINT
            Public ptMaxSize As POINT
            Public ptMaxPosition As POINT
            Public ptMinTrackSize As POINT
            Public ptMaxTrackSize As POINT
        End Structure

        <StructLayout(LayoutKind.Sequential, CharSet:=CharSet.Auto)>
        Private Structure MONITORINFO
            Public cbSize As Integer
            Public rcMonitor As RECT
            Public rcWork As RECT
            Public dwFlags As Integer
        End Structure

        <StructLayout(LayoutKind.Sequential)>
        Private Structure RECT
            Public Left As Integer
            Public Top As Integer
            Public Right As Integer
            Public Bottom As Integer
        End Structure

        <DllImport("dwmapi.dll")>
        Private Function DwmSetWindowAttribute(
            hwnd As IntPtr,
            attr As Integer,
            ByRef attrValue As Integer,
            attrSize As Integer) As Integer
        End Function

        <DllImport("user32.dll")>
        Private Function MonitorFromWindow(hwnd As IntPtr, dwFlags As Integer) As IntPtr
        End Function

        <DllImport("user32.dll", CharSet:=CharSet.Auto)>
        Private Function GetMonitorInfo(hMonitor As IntPtr, ByRef lpmi As MONITORINFO) As Boolean
        End Function

        Public Sub Attach(window As Window, rootBorder As Border)
            If window Is Nothing OrElse rootBorder Is Nothing Then Return

            Dim syncMaximizeBounds As Action = Sub()
                                                   If window.WindowState = WindowState.Maximized Then
                                                       rootBorder.Padding = New Thickness(0)
                                                       rootBorder.BorderThickness = New Thickness(0)
                                                   Else
                                                       rootBorder.Padding = New Thickness(0)
                                                       rootBorder.BorderThickness = New Thickness(1)
                                                   End If
                                               End Sub

            Dim syncDwm As Action = Sub() ApplyDwmAttributes(window)
            Dim onThemeChanged As EventHandler = Sub(s, e) syncDwm()

            Dim hwndSrc As HwndSource = Nothing
            AddHandler window.SourceInitialized, Sub(s, e)
                                                     syncDwm()
                                                     syncMaximizeBounds()
                                                     Dim hwnd = New WindowInteropHelper(window).Handle
                                                     hwndSrc = HwndSource.FromHwnd(hwnd)
                                                     hwndSrc?.AddHook(AddressOf WindowProc)
                                                 End Sub
            AddHandler window.StateChanged, Sub(s, e) syncMaximizeBounds()
            AddHandler ThemeManager.Changed, onThemeChanged
            AddHandler window.Closed, Sub(s, e)
                                          RemoveHandler ThemeManager.Changed, onThemeChanged
                                          hwndSrc?.RemoveHook(AddressOf WindowProc)
                                          hwndSrc = Nothing
                                      End Sub

            syncMaximizeBounds()
        End Sub

        Private Function WindowProc(hwnd As IntPtr, msg As Integer, wParam As IntPtr, lParam As IntPtr, ByRef handled As Boolean) As IntPtr
            If msg = WmGetMinMaxInfo Then
                Dim mmi = Marshal.PtrToStructure(Of MINMAXINFO)(lParam)
                Dim monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest)
                If monitor <> IntPtr.Zero Then
                    Dim info = New MONITORINFO With {.cbSize = Marshal.SizeOf(GetType(MONITORINFO))}
                    If GetMonitorInfo(monitor, info) Then
                        Dim work = info.rcWork
                        Dim bounds = info.rcMonitor
                        mmi.ptMaxPosition.x = Math.Abs(work.Left - bounds.Left)
                        mmi.ptMaxPosition.y = Math.Abs(work.Top - bounds.Top)
                        mmi.ptMaxSize.x = Math.Abs(work.Right - work.Left)
                        mmi.ptMaxSize.y = Math.Abs(work.Bottom - work.Top)
                    End If
                End If
                Marshal.StructureToPtr(mmi, lParam, True)
                handled = True
            End If
            Return IntPtr.Zero
        End Function

        Public Sub ApplyDwmAttributes(window As Window)
            Try
                Dim hwnd = New WindowInteropHelper(window).Handle
                If hwnd = IntPtr.Zero Then Return

                Dim darkMode As Integer = If(ThemeManager.IsLight, 0, 1)
                DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, darkMode, Marshal.SizeOf(GetType(Integer)))
                DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeLegacy, darkMode, Marshal.SizeOf(GetType(Integer)))

                Dim cornerPref As Integer = DwmwcpRound
                DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, cornerPref, Marshal.SizeOf(GetType(Integer)))

                ' COLORREF is 0x00BBGGRR: dark border #2E3644, light border #CFD7E3
                Dim borderColor As Integer = If(ThemeManager.IsLight, &H00E3D7CF, &H0044362E)
                DwmSetWindowAttribute(hwnd, DwmwaBorderColor, borderColor, Marshal.SizeOf(GetType(Integer)))

                Dim backdrop As Integer
                Select Case ThemeManager.CurrentBackdropMode
                    Case "Acrylic"
                        backdrop = DwmsbtTransientWindow
                    Case "Solid"
                        backdrop = DwmsbtNone
                    Case Else
                        backdrop = DwmsbtTabbedWindow
                End Select
                DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, backdrop, Marshal.SizeOf(GetType(Integer)))
            Catch
                ' Older Windows builds without these DWM attributes fall back gracefully.
            End Try
        End Sub

    End Module

End Namespace
