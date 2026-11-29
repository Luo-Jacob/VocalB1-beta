Imports System.Collections.Specialized
Imports System.ComponentModel
Imports System.IO
Imports System.Windows
Imports System.Windows.Controls
Imports System.Windows.Input
Imports System.Windows.Threading
Imports VocalB1.App.Controls
Imports VocalB1.App.Services
Imports VocalB1.App.ViewModels
Imports VocalB1.Core.Serialization

Partial Public Class MainWindow
    Inherits Window

    Private _viewModel As MainViewModel

    Public Sub New()
        InitializeComponent()
        WindowChromeHelper.Attach(Me, WindowRootBorder)
        AddHandler DataContextChanged, Sub() AttachViewModel()
        AddHandler Loaded, Sub()
                               _viewModel?.BeginLanguageSelection()
                               LanguageService.Apply(Me)
                               SyncMaximizeButtonGlyph()
                               SyncPanelLayout(forceRestore:=True)
                               MotionHelper.PlayWindowEntrance(WindowRootBorder)
                           End Sub
        AddHandler StateChanged, Sub() SyncMaximizeButtonGlyph()
        AddHandler Closing, AddressOf OnWindowClosing
    End Sub

    Private Sub AttachViewModel()
        If _viewModel IsNot Nothing Then
            RemoveHandler _viewModel.Logs.CollectionChanged, AddressOf OnLogsChanged
            RemoveHandler _viewModel.LayoutChanged, AddressOf OnLayoutChanged
        End If

        _viewModel = TryCast(DataContext, MainViewModel)

        If _viewModel IsNot Nothing Then
            AddHandler _viewModel.Logs.CollectionChanged, AddressOf OnLogsChanged
            AddHandler _viewModel.LayoutChanged, AddressOf OnLayoutChanged
            ApplyWindowGeometryFromPreferences()
            SyncPanelLayout(forceRestore:=True)
        End If
    End Sub

    Private Sub ApplyWindowGeometryFromPreferences()
        If _viewModel Is Nothing Then Return
        Dim prefs = _viewModel.Preferences
        If prefs.WindowWidth >= MinWidth Then Width = prefs.WindowWidth
        If prefs.WindowHeight >= MinHeight Then Height = prefs.WindowHeight
        If prefs.IsMaximized Then WindowState = WindowState.Maximized
    End Sub

    Private Sub OnLayoutChanged(sender As Object, e As EventArgs)
        SyncPanelLayout(forceRestore:=False)
    End Sub

    Private Sub SyncPanelLayout(forceRestore As Boolean)
        If _viewModel Is Nothing OrElse LeftPanelCol Is Nothing OrElse RightPanelCol Is Nothing Then Return

        Dim prefs = _viewModel.Preferences
        If Not forceRestore Then
            If LeftOutlinerPanel.Visibility = Visibility.Visible AndAlso LeftPanelCol.ActualWidth >= 200.0 Then
                prefs.LeftPanelWidth = LeftPanelCol.ActualWidth
            End If
            If RightLogPanel.Visibility = Visibility.Visible AndAlso RightPanelCol.ActualWidth >= 220.0 Then
                prefs.RightPanelWidth = RightPanelCol.ActualWidth
            End If
        End If

        If _viewModel.ShowLeftPanel Then
            Dim wasHidden = (LeftOutlinerPanel.Visibility <> Visibility.Visible)
            LeftOutlinerPanel.Visibility = Visibility.Visible
            LeftSplitter.Visibility = Visibility.Visible
            LeftPanelCol.MinWidth = 220
            LeftPanelCol.Width = New GridLength(Math.Max(220.0, prefs.LeftPanelWidth))
            LeftSplitterCol.Width = New GridLength(5)
            If wasHidden AndAlso Not forceRestore Then MotionHelper.PlayPanelEntrance(LeftOutlinerPanel)
        Else
            LeftOutlinerPanel.Visibility = Visibility.Collapsed
            LeftSplitter.Visibility = Visibility.Collapsed
            LeftPanelCol.MinWidth = 0
            LeftPanelCol.Width = New GridLength(0)
            LeftSplitterCol.Width = New GridLength(0)
        End If

        If _viewModel.ShowRightPanel Then
            Dim wasHidden = (RightLogPanel.Visibility <> Visibility.Visible)
            RightLogPanel.Visibility = Visibility.Visible
            RightSplitter.Visibility = Visibility.Visible
            RightPanelCol.MinWidth = 240
            RightPanelCol.Width = New GridLength(Math.Max(240.0, prefs.RightPanelWidth))
            RightSplitterCol.Width = New GridLength(5)
            If wasHidden AndAlso Not forceRestore Then MotionHelper.PlayPanelEntrance(RightLogPanel)
        Else
            RightLogPanel.Visibility = Visibility.Collapsed
            RightSplitter.Visibility = Visibility.Collapsed
            RightPanelCol.MinWidth = 0
            RightPanelCol.Width = New GridLength(0)
            RightSplitterCol.Width = New GridLength(0)
        End If
    End Sub

    Private Sub SyncMaximizeButtonGlyph()
        If MaximizeRestoreButton Is Nothing Then Return
        If WindowState = WindowState.Maximized Then
            MaximizeRestoreButton.ToolTip = LanguageService.Translate("向下还原")
        Else
            MaximizeRestoreButton.ToolTip = LanguageService.Translate("最大化")
        End If
    End Sub

    Private Sub OnMinimizeClick(sender As Object, e As RoutedEventArgs)
        WindowState = WindowState.Minimized
    End Sub

    Private Sub OnMaximizeRestoreClick(sender As Object, e As RoutedEventArgs)
        WindowState = If(WindowState = WindowState.Maximized, WindowState.Normal, WindowState.Maximized)
    End Sub

    Private Sub OnCloseClick(sender As Object, e As RoutedEventArgs)
        Close()
    End Sub

    Private Sub OnMainWorkspaceTabsSelectionChanged(sender As Object, e As SelectionChangedEventArgs)
        If Not ReferenceEquals(e.OriginalSource, sender) Then Return
        Dim tabs = TryCast(sender, TabControl)
        If tabs Is Nothing OrElse Not IsLoaded Then Return
        Dim host = TryCast(tabs.Template?.FindName("PART_SelectedContentHost", tabs), FrameworkElement)
        If host IsNot Nothing Then
            MotionHelper.PlayContentTransition(host)
        End If
    End Sub

    Private Sub OnLogsChanged(sender As Object, e As NotifyCollectionChangedEventArgs)
        Dispatcher.BeginInvoke(New Action(Sub()
                                              If LogList.Items.Count > 0 Then
                                                  LogList.ScrollIntoView(LogList.Items(0))
                                              End If
                                          End Sub), DispatcherPriority.Background)
    End Sub

    Private Sub OnRollEditCommitted(sender As Object, e As EventArgs)
        _viewModel?.OnRollEdited()
    End Sub

    Private Sub OnLyricInputKeyDown(sender As Object, e As KeyEventArgs)
        If e.Key <> Key.Enter Then Return
        Dim box = TryCast(sender, TextBox)
        box?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource()
        _viewModel?.CommitLyricCommand.Execute(Nothing)
        e.Handled = True
    End Sub

    Private Sub OnLyricInputLostFocus(sender As Object, e As RoutedEventArgs)
        Dim box = TryCast(sender, TextBox)
        box?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource()
        _viewModel?.CommitLyricCommand.Execute(Nothing)
    End Sub

    Private Sub OnRollNoteAddRequested(sender As Object, e As NoteAddEventArgs)
        _viewModel?.AddNoteAt(e.Beat, e.Semitone)
    End Sub

    Private Sub OnRollNoteDrawRequested(sender As Object, e As NoteDrawEventArgs)
        _viewModel?.DrawNoteAt(e.BeatStart, e.BeatEnd, e.Semitone)
    End Sub

    Private Sub OnRollPlayheadGrabbed(sender As Object, e As EventArgs)
        Dim roll = TryCast(sender, PianoRollView)
        If roll IsNot Nothing AndAlso roll.PlayheadBeat.HasValue Then
            _viewModel?.SeekToBeat(roll.PlayheadBeat.Value)
        End If
    End Sub

    Private Sub OnRollPitchPreviewRequested(sender As Object, semitone As Integer)
        PreviewSynthPlayer.PlayPitch(semitone)
    End Sub

    Private Sub OnRollLoopRegionRequested(sender As Object, region As Tuple(Of Double, Double))
        If region IsNot Nothing Then
            _viewModel?.SetLoopRegion(region.Item1, region.Item2)
        End If
    End Sub

    Private Sub OnWindowPreviewKeyDown(sender As Object, e As KeyEventArgs)
        If _viewModel IsNot Nothing AndAlso _viewModel.IsAnalyzingVoicebank Then
            e.Handled = True
        End If
    End Sub

    Private Sub OnAnalysisOverlayIsVisibleChanged(sender As Object, e As DependencyPropertyChangedEventArgs)
        Dim overlay = TryCast(sender, UIElement)
        If overlay IsNot Nothing AndAlso TypeOf e.NewValue Is Boolean AndAlso CBool(e.NewValue) Then
            overlay.Focus()
            If AnalysisDialogCard IsNot Nothing Then
                MotionHelper.PlayOverlayEntrance(AnalysisDialogCard)
            End If
        End If
    End Sub

    Private Sub OnWindowDragOver(sender As Object, e As DragEventArgs)
        If _viewModel IsNot Nothing AndAlso _viewModel.IsAnalyzingVoicebank Then
            e.Effects = DragDropEffects.None
            e.Handled = True
            Return
        End If

        e.Effects = If(IsDroppable(e.Data), DragDropEffects.Copy, DragDropEffects.None)
        e.Handled = True
    End Sub

    Private Shared Function IsDroppable(data As IDataObject) As Boolean
        If Not data.GetDataPresent(DataFormats.FileDrop) Then Return False
        Dim paths = TryCast(data.GetData(DataFormats.FileDrop), String())
        If paths Is Nothing OrElse paths.Length = 0 Then Return False
        Return File.Exists(paths(0)) AndAlso (ProjectJson.IsProjectFile(paths(0)) OrElse String.Equals(Path.GetExtension(paths(0)), ".ust", StringComparison.OrdinalIgnoreCase))
    End Function

    Private Sub OnWindowDrop(sender As Object, e As DragEventArgs)
        e.Handled = True
        If _viewModel IsNot Nothing AndAlso _viewModel.IsAnalyzingVoicebank Then Return
        If Not e.Data.GetDataPresent(DataFormats.FileDrop) Then Return
        Dim paths = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
        If paths Is Nothing OrElse paths.Length = 0 Then Return

        Dim pathVal = paths(0)
        If Not File.Exists(pathVal) Then Return

        If ProjectJson.IsProjectFile(pathVal) Then
            Dispatcher.BeginInvoke(New Action(Sub() _viewModel?.OpenProjectFromPath(pathVal)))
        ElseIf String.Equals(Path.GetExtension(pathVal), ".ust", StringComparison.OrdinalIgnoreCase) Then
            Dispatcher.BeginInvoke(New Action(Sub() _viewModel?.ImportUstFromPath(pathVal)))
        End If
    End Sub

    Private Sub OnWindowClosing(sender As Object, e As CancelEventArgs)
        If _viewModel IsNot Nothing AndAlso Not _viewModel.ConfirmDiscardChanges("退出") Then
            e.Cancel = True
            Return
        End If

        If _viewModel IsNot Nothing Then
            Dim prefs = _viewModel.Preferences
            prefs.IsMaximized = (WindowState = WindowState.Maximized)
            If WindowState = WindowState.Normal Then
                prefs.WindowWidth = Width
                prefs.WindowHeight = Height
            End If
            If LeftOutlinerPanel.Visibility = Visibility.Visible AndAlso LeftPanelCol.ActualWidth >= 200.0 Then
                prefs.LeftPanelWidth = LeftPanelCol.ActualWidth
            End If
            If RightLogPanel.Visibility = Visibility.Visible AndAlso RightPanelCol.ActualWidth >= 220.0 Then
                prefs.RightPanelWidth = RightPanelCol.ActualWidth
            End If
            prefs.Save()
        End If
    End Sub

    Private Sub OnToolsPopupActionClick(sender As Object, e As RoutedEventArgs)
        If ToolsExportToggle IsNot Nothing Then
            ToolsExportToggle.IsChecked = False
        End If
    End Sub
End Class
