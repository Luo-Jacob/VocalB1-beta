Imports System.Globalization
Imports System.Windows
Imports System.Windows.Controls
Imports System.Windows.Input
Imports System.Windows.Media
Imports VocalB1.App.Services
Imports VocalB1.Core.Models
Imports VocalB1.PluginHost

Namespace Controls

    ''' <summary>
    ''' Implemented by the view model that owns the canvas, so the control can push undo steps and refresh
    ''' derived lists without knowing anything about the window.
    ''' </summary>
    Public Interface INodeGraphHost
        Sub PushGraphUndo()
        Sub NotifyGraphChanged()
        Function SuggestedOutputKey() As String
        Function GetPluginNodes() As IReadOnlyList(Of LoadedPluginNodeItem)
    End Interface

    ''' <summary>
    ''' Blender-style node canvas. Supports built-in nodes and plugin-contributed custom nodes.
    ''' </summary>
    Public NotInheritable Class NodeGraphView
        Inherits Canvas

        Private Const NodeWidth As Double = 178
        Private Const HeaderHeight As Double = 26
        Private Const SubtitleHeight As Double = 16
        Private Const RowHeight As Double = 20
        Private Const BodyPadding As Double = 6
        Private Const SocketRadius As Double = 5
        Private Const SocketHitRadius As Double = 9
        Private Const NodeRadius As Double = 7

        Private Shared ReadOnly CanvasColor As Color = Color.FromRgb(&H1A, &H1A, &H1C)
        Private Shared ReadOnly BodyColor As Color = Color.FromRgb(&H2B, &H2B, &H2E)
        Private Shared ReadOnly BodyBorderColor As Color = Color.FromRgb(&H12, &H12, &H14)
        Private Shared ReadOnly SubtitleColor As Color = Color.FromRgb(&H9E, &H9E, &HA4)
        Private Shared ReadOnly SocketColor As Color = Color.FromRgb(&H8E, &H8E, &H96)
        Private Shared ReadOnly SelectionColor As Color = Color.FromRgb(&HE8, &HA3, &H3D)
        Private Shared ReadOnly TextColor As Color = Color.FromRgb(&HF2, &HF2, &HF4)

        Private ReadOnly _selection As New List(Of ParameterNode)()
        Private ReadOnly _canvasBrush As Brush = Frozen(CanvasColor)
        Private ReadOnly _typeface As New Typeface("Microsoft YaHei UI, Segoe UI")
        Private ReadOnly _boldTypeface As New Typeface(
            New FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal)

        Private _dragStartScreen As Point
        Private _dragStartGraph As Point
        Private _moving As Boolean
        Private _moveStarted As Boolean
        Private _boxSelecting As Boolean
        Private _boxStart As Point
        Private _boxCurrent As Point
        Private _panning As Boolean
        Private _panStartScreen As Point
        Private _panStartX As Double
        Private _panStartY As Double
        Private _linkSourceNode As ParameterNode
        Private _linkSourceSocket As Integer
        Private _linkSourceIsOutput As Boolean
        Private _linkCurrent As Point
        Private _syncingSelection As Boolean
        Private _lastContextPoint As Point

        Public Sub New()
            ClipToBounds = True
            Focusable = True
            FocusVisualStyle = Nothing
            Background = _canvasBrush
            SnapsToDevicePixels = True
            ContextMenu = New ContextMenu()
            AddHandler ContextMenuOpening, Sub() BuildContextMenu()
            AddHandler Loaded, Sub() AddHandler LanguageService.Changed, AddressOf OnLanguageChanged
            AddHandler Unloaded, Sub() RemoveHandler LanguageService.Changed, AddressOf OnLanguageChanged
        End Sub

        Private Sub OnLanguageChanged(sender As Object, e As EventArgs)
            InvalidateVisual()
        End Sub

        Public Shared ReadOnly GraphProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(Graph), GetType(ParameterNodeGraph), GetType(NodeGraphView),
            New FrameworkPropertyMetadata(Nothing, FrameworkPropertyMetadataOptions.AffectsRender,
                Sub(d, e) CType(d, NodeGraphView).OnGraphChanged()))

        Public Shared ReadOnly RevisionProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(Revision), GetType(Integer), GetType(NodeGraphView),
            New FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly FrameRevisionProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(FrameRevision), GetType(Integer), GetType(NodeGraphView),
            New FrameworkPropertyMetadata(0, Sub(d, e) CType(d, NodeGraphView).FrameAll()))

        Public Shared ReadOnly SelectedNodeProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(SelectedNode), GetType(ParameterNode), GetType(NodeGraphView),
            New FrameworkPropertyMetadata(Nothing,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                Sub(d, e) CType(d, NodeGraphView).OnSelectedNodeChanged(TryCast(e.NewValue, ParameterNode))))

        Public Property Graph As ParameterNodeGraph
            Get
                Return CType(GetValue(GraphProperty), ParameterNodeGraph)
            End Get
            Set(value As ParameterNodeGraph)
                SetValue(GraphProperty, value)
            End Set
        End Property

        Public Property FrameRevision As Integer
            Get
                Return CInt(GetValue(FrameRevisionProperty))
            End Get
            Set(value As Integer)
                SetValue(FrameRevisionProperty, value)
            End Set
        End Property

        Public Property Revision As Integer
            Get
                Return CInt(GetValue(RevisionProperty))
            End Get
            Set(value As Integer)
                SetValue(RevisionProperty, value)
            End Set
        End Property

        Public Property SelectedNode As ParameterNode
            Get
                Return CType(GetValue(SelectedNodeProperty), ParameterNode)
            End Get
            Set(value As ParameterNode)
                SetValue(SelectedNodeProperty, value)
            End Set
        End Property

        Private ReadOnly Property Host As INodeGraphHost
            Get
                Return TryCast(DataContext, INodeGraphHost)
            End Get
        End Property

        Private ReadOnly Property Zoom As Double
            Get
                Return If(Graph IsNot Nothing AndAlso Graph.Zoom > 0, Graph.Zoom, 1.0)
            End Get
        End Property

        Private ReadOnly Property PanX As Double
            Get
                Return If(Graph IsNot Nothing, Graph.PanX, 0.0)
            End Get
        End Property

        Private ReadOnly Property PanY As Double
            Get
                Return If(Graph IsNot Nothing, Graph.PanY, 0.0)
            End Get
        End Property

        Public Sub Refresh()
            InvalidateVisual()
        End Sub

        Public Sub FrameAll()
            Dim g = Graph
            If g Is Nothing OrElse g.Nodes.Count = 0 OrElse ActualWidth < 40 OrElse ActualHeight < 40 Then
                Return
            End If

            Dim bounds = Rect.Empty
            For Each node In g.Nodes
                bounds.Union(NodeRect(node))
            Next
            If bounds.IsEmpty OrElse bounds.Width < 1 OrElse bounds.Height < 1 Then Return

            Dim z = Math.Clamp(Math.Min((ActualWidth - 60) / bounds.Width, (ActualHeight - 60) / bounds.Height), 0.4, 1.3)
            g.Zoom = z
            g.PanX = (ActualWidth - bounds.Width * z) / 2 - bounds.X * z
            g.PanY = (ActualHeight - bounds.Height * z) / 2 - bounds.Y * z
            InvalidateVisual()
        End Sub

        Private Sub OnGraphChanged()
            _selection.Clear()
            _linkSourceNode = Nothing
            _syncingSelection = True
            SetCurrentValue(SelectedNodeProperty, Nothing)
            _syncingSelection = False
            InvalidateVisual()
        End Sub

        Private Sub OnSelectedNodeChanged(node As ParameterNode)
            If _syncingSelection Then Return
            _selection.Clear()
            If node IsNot Nothing Then _selection.Add(node)
            InvalidateVisual()
        End Sub

        Private Shared Function SocketRows(node As ParameterNode) As Integer
            Dim definition = node.ResolveDefinition()
            Return Math.Max(1, Math.Max(definition.Inputs.Length, definition.Outputs.Length))
        End Function

        Private Shared Function NodeHeight(node As ParameterNode) As Double
            Return HeaderHeight + SubtitleHeight + BodyPadding * 2 + SocketRows(node) * RowHeight
        End Function

        Private Shared Function NodeRect(node As ParameterNode) As Rect
            Return New Rect(node.X, node.Y, NodeWidth, NodeHeight(node))
        End Function

        Private Shared Function RowCenterY(node As ParameterNode, index As Integer) As Double
            Return node.Y + HeaderHeight + SubtitleHeight + BodyPadding + index * RowHeight + RowHeight / 2
        End Function

        Private Shared Function InputSocket(node As ParameterNode, index As Integer) As Point
            Return New Point(node.X, RowCenterY(node, index))
        End Function

        Private Shared Function OutputSocket(node As ParameterNode, index As Integer) As Point
            Return New Point(node.X + NodeWidth, RowCenterY(node, index))
        End Function

        Private Function ToGraph(screen As Point) As Point
            Return New Point((screen.X - PanX) / Zoom, (screen.Y - PanY) / Zoom)
        End Function

        Protected Overrides Sub OnRender(dc As DrawingContext)
            dc.DrawRectangle(_canvasBrush, Nothing, New Rect(RenderSize))

            Dim g = Graph
            If g Is Nothing Then
                DrawCentered(dc, LanguageService.Translate("未选择参数数据块 · 在左侧大纲中选择一个参数"), 12, SubtitleColor)
                Return
            End If

            If g.Nodes.Count = 0 Then
                DrawCentered(dc, LanguageService.Translate("右键添加节点 · 四个汇总节点接入参数输出后生效"), 12, SubtitleColor)
                Return
            End If

            dc.PushTransform(New TranslateTransform(g.PanX, g.PanY))
            dc.PushTransform(New ScaleTransform(g.Zoom, g.Zoom))

            For Each link In g.Links
                DrawLink(dc, g, link)
            Next
            If _linkSourceNode IsNot Nothing Then
                DrawPendingLink(dc)
            End If

            For Each node In g.Nodes
                DrawNode(dc, node)
            Next

            If _boxSelecting Then
                DrawBoxSelection(dc)
            End If

            dc.Pop()
            dc.Pop()

            DrawHint(dc)
        End Sub

        Private Sub DrawLink(dc As DrawingContext, g As ParameterNodeGraph, link As NodeLink)
            Dim source = g.Find(link.FromNode)
            Dim target = g.Find(link.ToNode)
            If source Is Nothing OrElse target Is Nothing Then Return

            Dim startPt = OutputSocket(source, link.FromSocket)
            Dim endPt = InputSocket(target, link.ToSocket)
            Dim col = ParseColor(source.ResolveDefinition().Color)
            Dim pen = New Pen(Frozen(Lighten(col, 0.35), 0.72), 2.2) With {
                .StartLineCap = PenLineCap.Round,
                .EndLineCap = PenLineCap.Round
            }
            pen.Freeze()
            dc.DrawGeometry(Nothing, pen, NoodleGeometry(startPt, endPt))
        End Sub

        Private Sub DrawPendingLink(dc As DrawingContext)
            Dim source = _linkSourceNode
            Dim startPt = If(_linkSourceIsOutput, OutputSocket(source, _linkSourceSocket), InputSocket(source, _linkSourceSocket))
            Dim pen = New Pen(Frozen(SelectionColor, 0.9), 2) With {
                .DashStyle = New DashStyle(New Double() {4, 3}, 0)
            }
            pen.Freeze()
            dc.DrawGeometry(Nothing, pen, If(_linkSourceIsOutput, NoodleGeometry(startPt, _linkCurrent), NoodleGeometry(_linkCurrent, startPt)))
        End Sub

        Private Shared Function NoodleGeometry(startPt As Point, endPt As Point) As StreamGeometry
            Dim dx = Math.Max(40, Math.Abs(endPt.X - startPt.X) * 0.5)
            Dim geometry = New StreamGeometry()
            Using ctx = geometry.Open()
                ctx.BeginFigure(startPt, False, False)
                ctx.BezierTo(New Point(startPt.X + dx, startPt.Y), New Point(endPt.X - dx, endPt.Y), endPt, True, False)
            End Using
            geometry.Freeze()
            Return geometry
        End Function

        Private Sub DrawNode(dc As DrawingContext, node As ParameterNode)
            Dim definition = node.ResolveDefinition()
            Dim header = ParseColor(definition.Color)
            Dim rect = NodeRect(node)
            Dim selected = _selection.Contains(node)

            dc.DrawRoundedRectangle(Frozen(Color.FromArgb(90, 0, 0, 0)), Nothing,
                New Rect(rect.X + 3, rect.Y + 4, rect.Width, rect.Height), NodeRadius, NodeRadius)

            dc.DrawRoundedRectangle(Frozen(BodyColor), New Pen(Frozen(BodyBorderColor), 1), rect, NodeRadius, NodeRadius)
            dc.DrawGeometry(Frozen(If(node.Muted, Desaturate(header), header)), Nothing, TopRounded(rect, NodeRadius))

            If selected Then
                Dim outline = New Pen(Frozen(SelectionColor), 1.8)
                outline.Freeze()
                dc.DrawRoundedRectangle(Nothing, outline, rect, NodeRadius, NodeRadius)
            End If

            DrawText(dc, NodeText.Title(node), New Point(node.X + 10, node.Y + 5), Frozen(TextColor), 11.5,
                maxWidth:=NodeWidth - 20, bold:=True, strike:=node.Muted)

            DrawText(dc, NodeText.Subtitle(node), New Point(node.X + 10, node.Y + HeaderHeight + 1),
                Frozen(SubtitleColor), 9.5, maxWidth:=NodeWidth - 20)

            If node.Muted Then
                DrawText(dc, LanguageService.Translate("已静音"), New Point(node.X + NodeWidth - 48, node.Y + 5),
                    Frozen(Color.FromRgb(&HD9, &HA0, &H60)), 9)
            End If

            For i As Integer = 0 To definition.Inputs.Length - 1
                Dim pt = InputSocket(node, i)
                dc.DrawEllipse(Frozen(SocketColor), New Pen(Frozen(BodyBorderColor), 1), pt, SocketRadius, SocketRadius)
                DrawText(dc, NodeText.Socket(definition.Inputs(i).Name), New Point(pt.X + 9, pt.Y - 7),
                    Frozen(Color.FromRgb(&HC6, &HC6, &HCC)), 9.5, maxWidth:=NodeWidth / 2 + 12)
            Next

            For i As Integer = 0 To definition.Outputs.Length - 1
                Dim pt = OutputSocket(node, i)
                dc.DrawEllipse(Frozen(Lighten(header, 0.45)), New Pen(Frozen(BodyBorderColor), 1), pt, SocketRadius, SocketRadius)
                DrawText(dc, NodeText.Socket(definition.Outputs(i).Name), New Point(0, pt.Y - 7),
                    Frozen(Color.FromRgb(&HC6, &HC6, &HCC)), 9.5, maxWidth:=NodeWidth / 2 + 12,
                    alignRight:=True, rightEdge:=pt.X - 9)
            Next
        End Sub

        Private Sub DrawBoxSelection(dc As DrawingContext)
            Dim rect = New Rect(_boxStart, _boxCurrent)
            Dim fill = New SolidColorBrush(Color.FromArgb(40, &HE8, &HA3, &H3D))
            fill.Freeze()
            Dim pen = New Pen(Frozen(SelectionColor, 0.8), 1) With {
                .DashStyle = New DashStyle(New Double() {3, 2}, 0)
            }
            pen.Freeze()
            dc.DrawRectangle(fill, pen, rect)
        End Sub

        Private Sub DrawCentered(dc As DrawingContext, text As String, size As Double, color As Color)
            Dim formatted = FormatText(text, size, Frozen(color), ActualWidth - 40)
            dc.DrawText(formatted, New Point((ActualWidth - formatted.Width) / 2, (ActualHeight - formatted.Height) / 2))
        End Sub

        Private Sub DrawHint(dc As DrawingContext)
            Dim text = LanguageService.Translate("左键拖动节点 · 从插口拖出连线 · 框选 · Delete 删除 · 滚轮缩放 · 中键平移 · 右键添加节点")
            Dim formatted = FormatText(text, 10, Frozen(Color.FromRgb(&H7C, &H7C, &H84)), Math.Max(100, ActualWidth - 160))
            dc.DrawText(formatted, New Point(14, Math.Max(6, ActualHeight - formatted.Height - 8)))
        End Sub

        Private Sub DrawText(dc As DrawingContext, text As String, origin As Point, brush As Brush, size As Double,
                             Optional maxWidth As Double = 0, Optional bold As Boolean = False,
                             Optional alignRight As Boolean = False, Optional strike As Boolean = False,
                             Optional rightEdge As Double = 0)
            Dim formatted = FormatText(text, size, brush, maxWidth, bold, strike)
            Dim x = If(alignRight, rightEdge - formatted.Width, origin.X)
            dc.DrawText(formatted, New Point(x, origin.Y))
        End Sub

        Private Function FormatText(text As String, size As Double, brush As Brush, maxWidth As Double,
                                    Optional bold As Boolean = False, Optional strike As Boolean = False) As FormattedText
            Dim formatted = New FormattedText(
                If(text, String.Empty),
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                If(bold, _boldTypeface, _typeface),
                size,
                brush,
                VisualTreeHelper.GetDpi(Me).PixelsPerDip) With {
                .MaxTextWidth = If(maxWidth > 8, maxWidth, Double.PositiveInfinity),
                .MaxLineCount = 1,
                .Trimming = TextTrimming.CharacterEllipsis
            }
            If strike Then formatted.SetTextDecorations(TextDecorations.Strikethrough)
            Return formatted
        End Function

        Private Structure HitSocketResult
            Public Node As ParameterNode
            Public Index As Integer
            Public IsOutput As Boolean
        End Structure

        Protected Overrides Sub OnMouseLeftButtonDown(e As MouseButtonEventArgs)
            MyBase.OnMouseLeftButtonDown(e)
            Focus()
            Dim screen = e.GetPosition(Me)
            Dim pt = ToGraph(screen)

            Dim socketHit = HitSocket(pt)
            If socketHit.HasValue Then
                _linkSourceNode = socketHit.Value.Node
                _linkSourceSocket = socketHit.Value.Index
                _linkSourceIsOutput = socketHit.Value.IsOutput
                _linkCurrent = pt
                CaptureMouse()
                e.Handled = True
                Return
            End If

            Dim node = HitNode(pt)
            If node IsNot Nothing Then
                Dim additive = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) OrElse Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)
                If additive Then
                    If Not _selection.Remove(node) Then _selection.Add(node)
                ElseIf Not _selection.Contains(node) Then
                    _selection.Clear()
                    _selection.Add(node)
                End If

                _syncingSelection = True
                SetCurrentValue(SelectedNodeProperty, _selection.LastOrDefault())
                _syncingSelection = False

                _moving = True
                _dragStartScreen = screen
                _dragStartGraph = pt
                CaptureMouse()
                InvalidateVisual()
                e.Handled = True
                Return
            End If

            _selection.Clear()
            _syncingSelection = True
            SetCurrentValue(SelectedNodeProperty, Nothing)
            _syncingSelection = False

            _boxSelecting = True
            _boxStart = pt
            _boxCurrent = pt
            CaptureMouse()
            InvalidateVisual()
            e.Handled = True
        End Sub

        Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
            MyBase.OnMouseMove(e)
            Dim screen = e.GetPosition(Me)
            Dim pt = ToGraph(screen)

            If _panning Then
                Dim dx = screen.X - _panStartScreen.X
                Dim dy = screen.Y - _panStartScreen.Y
                If Graph IsNot Nothing Then
                    Graph.PanX = _panStartX + dx
                    Graph.PanY = _panStartY + dy
                End If
                InvalidateVisual()
                Return
            End If

            If _linkSourceNode IsNot Nothing Then
                _linkCurrent = pt
                InvalidateVisual()
                Return
            End If

            If _moving Then
                Dim dx = pt.X - _dragStartGraph.X
                Dim dy = pt.Y - _dragStartGraph.Y
                If Math.Abs(dx) > 0.01 OrElse Math.Abs(dy) > 0.01 Then
                    If Not _moveStarted Then
                        Host?.PushGraphUndo()
                        _moveStarted = True
                    End If
                    For Each node In _selection
                        node.X += dx
                        node.Y += dy
                    Next
                    _dragStartGraph = pt
                    InvalidateVisual()
                End If
                Return
            End If

            If _boxSelecting Then
                _boxCurrent = pt
                InvalidateVisual()
            End If
        End Sub

        Protected Overrides Sub OnMouseLeftButtonUp(e As MouseButtonEventArgs)
            MyBase.OnMouseLeftButtonUp(e)
            Dim pt = ToGraph(e.GetPosition(Me))

            If _linkSourceNode IsNot Nothing Then
                Dim socketHit = HitSocket(pt)
                If socketHit.HasValue AndAlso socketHit.Value.Node IsNot _linkSourceNode Then
                    Dim fromOutput = _linkSourceIsOutput
                    Dim fromNode = _linkSourceNode
                    Dim fromSocket = _linkSourceSocket
                    Dim toNode = socketHit.Value.Node
                    Dim toSocket = socketHit.Value.Index

                    If Not fromOutput AndAlso socketHit.Value.IsOutput Then
                        Dim tmpN = fromNode : fromNode = toNode : toNode = tmpN
                        Dim tmpS = fromSocket : fromSocket = toSocket : toSocket = tmpS
                    ElseIf fromOutput = socketHit.Value.IsOutput Then
                        fromNode = Nothing
                    End If

                    If fromNode IsNot Nothing Then
                        Host?.PushGraphUndo()
                        If Graph IsNot Nothing AndAlso Graph.Connect(fromNode.Id, fromSocket, toNode.Id, toSocket) Then
                            Host?.NotifyGraphChanged()
                        End If
                    End If
                End If

                _linkSourceNode = Nothing
                ReleaseMouseCapture()
                InvalidateVisual()
                e.Handled = True
                Return
            End If

            If _moving Then
                _moving = False
                _moveStarted = False
                ReleaseMouseCapture()
                Host?.NotifyGraphChanged()
                Return
            End If

            If _boxSelecting Then
                _boxSelecting = False
                ReleaseMouseCapture()
                Dim box = New Rect(_boxStart, _boxCurrent)
                If Graph IsNot Nothing Then
                    _selection.Clear()
                    For Each node In Graph.Nodes.Where(Function(n) box.IntersectsWith(NodeRect(n)))
                        _selection.Add(node)
                    Next
                End If
                _syncingSelection = True
                SetCurrentValue(SelectedNodeProperty, _selection.LastOrDefault())
                _syncingSelection = False
                InvalidateVisual()
            End If
        End Sub

        Protected Overrides Sub OnMouseDown(e As MouseButtonEventArgs)
            MyBase.OnMouseDown(e)
            If e.ChangedButton = MouseButton.Middle Then
                Focus()
                _panning = True
                _panStartScreen = e.GetPosition(Me)
                _panStartX = PanX
                _panStartY = PanY
                CaptureMouse()
                e.Handled = True
                Cursor = Cursors.ScrollAll
            End If
        End Sub

        Protected Overrides Sub OnMouseUp(e As MouseButtonEventArgs)
            MyBase.OnMouseUp(e)
            If e.ChangedButton = MouseButton.Middle AndAlso _panning Then
                _panning = False
                ReleaseMouseCapture()
                Cursor = Cursors.Arrow
                e.Handled = True
            End If
        End Sub

        Protected Overrides Sub OnMouseWheel(e As MouseWheelEventArgs)
            MyBase.OnMouseWheel(e)
            Dim g = Graph
            If g Is Nothing Then Return

            Dim screen = e.GetPosition(Me)
            Dim before = ToGraph(screen)
            Dim factor = If(e.Delta > 0, 1.12, 1.0 / 1.12)
            g.Zoom = Math.Clamp(g.Zoom * factor, 0.25, 2.5)
            g.PanX = screen.X - before.X * g.Zoom
            g.PanY = screen.Y - before.Y * g.Zoom
            InvalidateVisual()
            e.Handled = True
        End Sub

        Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
            MyBase.OnKeyDown(e)
            Select Case e.Key
                Case Key.Delete, Key.Back
                    DeleteSelection()
                    e.Handled = True
                Case Key.F2
                    If SelectedNode IsNot Nothing Then BeginRename(SelectedNode)
                    e.Handled = True
                Case Key.Home
                    FrameAll()
                    e.Handled = True
                Case Key.A
                    If Keyboard.Modifiers.HasFlag(ModifierKeys.Control) AndAlso Graph IsNot Nothing Then
                        _selection.Clear()
                        _selection.AddRange(Graph.Nodes)
                        InvalidateVisual()
                        e.Handled = True
                    End If
                Case Key.Escape
                    If _linkSourceNode IsNot Nothing Then
                        _linkSourceNode = Nothing
                        InvalidateVisual()
                    End If
                Case Key.M
                    If Keyboard.Modifiers.HasFlag(ModifierKeys.Control) AndAlso SelectedNode IsNot Nothing Then
                        Host?.PushGraphUndo()
                        SelectedNode.Muted = Not SelectedNode.Muted
                        Host?.NotifyGraphChanged()
                        InvalidateVisual()
                        e.Handled = True
                    End If
            End Select
        End Sub

        Protected Overrides Sub OnMouseRightButtonDown(e As MouseButtonEventArgs)
            MyBase.OnMouseRightButtonDown(e)
            Focus()
            Dim pt = ToGraph(e.GetPosition(Me))
            _lastContextPoint = pt
            Dim node = HitNode(pt)
            If node IsNot Nothing Then
                _selection.Clear()
                _selection.Add(node)
                _syncingSelection = True
                SetCurrentValue(SelectedNodeProperty, node)
                _syncingSelection = False
                InvalidateVisual()
            End If
        End Sub

        Private Sub BuildContextMenu()
            Dim menu = ContextMenu
            If menu Is Nothing Then Return

            menu.Items.Clear()
            Dim node = If(SelectedNode, HitNode(_lastContextPoint))

            If node IsNot Nothing Then
                menu.Items.Add(CreateMenuItem(LanguageService.Translate("重命名 (F2)"), Sub() BeginRename(node)))
                menu.Items.Add(CreateMenuItem(LanguageService.Translate(If(node.Muted, "取消静音", "静音")), Sub()
                                                                                                                  Host?.PushGraphUndo()
                                                                                                                  node.Muted = Not node.Muted
                                                                                                                  Host?.NotifyGraphChanged()
                                                                                                                  InvalidateVisual()
                                                                                                              End Sub))
                menu.Items.Add(CreateMenuItem(LanguageService.Translate("复制节点"), Sub() DuplicateNode(node)))
                menu.Items.Add(CreateMenuItem(LanguageService.Translate("删除节点 (Delete)"), AddressOf DeleteSelection))
                menu.Items.Add(New Separator())
            End If

            For Each grp In NodeCatalog.All.GroupBy(Function(d) d.Category)
                Dim parent = New MenuItem With {
                    .Header = LanguageService.TranslateFormat("添加 {0}", LanguageService.Translate(grp.Key))
                }
                For Each def In grp
                    Dim captured = def
                    Dim item = New MenuItem With {.Header = LanguageService.Translate(captured.Title)}
                    AddHandler item.Click, Sub() AddNode(captured.Kind, _lastContextPoint)
                    parent.Items.Add(item)
                Next
                menu.Items.Add(parent)
            Next

            Dim pluginNodes = Host?.GetPluginNodes()
            If pluginNodes IsNot Nothing AndAlso pluginNodes.Count > 0 Then
                Dim pluginMenu = New MenuItem With {.Header = LanguageService.Translate("添加 插件节点")}
                For Each pNode In pluginNodes
                    Dim captured = pNode
                    Dim item = New MenuItem With {.Header = $"{captured.Descriptor.Title} ({captured.PluginName})"}
                    AddHandler item.Click, Sub() AddPluginNode(captured, _lastContextPoint)
                    pluginMenu.Items.Add(item)
                Next
                menu.Items.Add(pluginMenu)
            End If

            menu.Items.Add(New Separator())
            menu.Items.Add(CreateMenuItem(LanguageService.Translate("整理到初始视图"), AddressOf ResetView))
        End Sub

        Private Shared Function CreateMenuItem(header As String, action As Action) As MenuItem
            Dim item = New MenuItem With {.Header = header}
            AddHandler item.Click, Sub() action()
            Return item
        End Function

        Private Sub AddNode(kind As NodeKind, position As Point)
            Dim g = Graph
            If g Is Nothing Then Return

            Host?.PushGraphUndo()
            Dim node = g.Add(kind, Math.Round(position.X), Math.Round(position.Y))
            If kind = NodeKind.ParameterInput Then
                node.Text = If(Host?.SuggestedOutputKey(), "breathGain")
            End If

            _selection.Clear()
            _selection.Add(node)
            _syncingSelection = True
            SetCurrentValue(SelectedNodeProperty, node)
            _syncingSelection = False
            Host?.NotifyGraphChanged()
            InvalidateVisual()
        End Sub

        Private Sub AddPluginNode(item As LoadedPluginNodeItem, position As Point)
            Dim g = Graph
            If g Is Nothing Then Return

            Host?.PushGraphUndo()
            Dim runtimeDef = New PluginNodeRuntimeDefinition With {
                .PluginId = item.PluginId,
                .NodeTypeId = item.Descriptor.NodeTypeId,
                .Title = item.Descriptor.Title,
                .Category = item.Descriptor.Category,
                .Color = item.Descriptor.Color,
                .Inputs = item.Descriptor.Inputs,
                .Outputs = item.Descriptor.Outputs
            }
            Dim node = g.AddPluginNode(item.PluginId, item.Descriptor.NodeTypeId, Math.Round(position.X), Math.Round(position.Y), runtimeDef)
            _selection.Clear()
            _selection.Add(node)
            _syncingSelection = True
            SetCurrentValue(SelectedNodeProperty, node)
            _syncingSelection = False
            Host?.NotifyGraphChanged()
            InvalidateVisual()
        End Sub

        Private Sub DuplicateNode(node As ParameterNode)
            Dim g = Graph
            If g Is Nothing Then Return

            Host?.PushGraphUndo()
            Dim copy = node.Clone()
            copy.Id = Guid.NewGuid().ToString("N")
            copy.X += 26
            copy.Y += 26
            g.Nodes.Add(copy)
            _selection.Clear()
            _selection.Add(copy)
            _syncingSelection = True
            SetCurrentValue(SelectedNodeProperty, copy)
            _syncingSelection = False
            Host?.NotifyGraphChanged()
            InvalidateVisual()
        End Sub

        Private Sub DeleteSelection()
            Dim g = Graph
            If g Is Nothing OrElse _selection.Count = 0 Then Return

            Host?.PushGraphUndo()
            For Each node In _selection.ToList()
                g.RemoveNode(node.Id)
            Next
            _selection.Clear()
            _syncingSelection = True
            SetCurrentValue(SelectedNodeProperty, Nothing)
            _syncingSelection = False
            Host?.NotifyGraphChanged()
            InvalidateVisual()
        End Sub

        Private Sub ResetView()
            Dim g = Graph
            If g Is Nothing Then Return
            g.PanX = 40
            g.PanY = 32
            g.Zoom = 1.0
            InvalidateVisual()
        End Sub

        Private Sub BeginRename(node As ParameterNode)
            For Each child In Children.OfType(Of TextBox)().ToList()
                Children.Remove(child)
            Next

            Dim box = New TextBox With {
                .Text = node.Label,
                .FontSize = 11.5 * Zoom,
                .Padding = New Thickness(2, 0, 2, 0),
                .MinHeight = HeaderHeight * Zoom,
                .Width = NodeWidth * Zoom
            }
            Canvas.SetLeft(box, node.X * Zoom + PanX)
            Canvas.SetTop(box, node.Y * Zoom + PanY)
            Children.Add(box)

            Dim committed = False
            Dim commit = Sub()
                             If committed Then Return
                             committed = True
                             Children.Remove(box)
                             Dim txt = box.Text.Trim()
                             If txt = node.Label Then Return
                             Host?.PushGraphUndo()
                             node.Label = txt
                             Host?.NotifyGraphChanged()
                             InvalidateVisual()
                         End Sub

            AddHandler box.KeyDown, Sub(s, ev)
                                        If ev.Key = Key.Enter Then
                                            commit()
                                            ev.Handled = True
                                        ElseIf ev.Key = Key.Escape Then
                                            committed = True
                                            Children.Remove(box)
                                            InvalidateVisual()
                                            ev.Handled = True
                                        End If
                                    End Sub
            AddHandler box.LostFocus, Sub() commit()

            box.Focus()
            box.SelectAll()
        End Sub

        Private Function HitNode(pt As Point) As ParameterNode
            Dim g = Graph
            If g Is Nothing Then Return Nothing
            For i As Integer = g.Nodes.Count - 1 To 0 Step -1
                If NodeRect(g.Nodes(i)).Contains(pt) Then Return g.Nodes(i)
            Next
            Return Nothing
        End Function

        Private Function HitSocket(pt As Point) As HitSocketResult?
            Dim g = Graph
            If g Is Nothing Then Return Nothing

            Dim radius = SocketHitRadius / Math.Max(0.35, Zoom)
            For i As Integer = g.Nodes.Count - 1 To 0 Step -1
                Dim node = g.Nodes(i)
                Dim definition = node.ResolveDefinition()

                For s As Integer = 0 To definition.Outputs.Length - 1
                    If Distance(OutputSocket(node, s), pt) <= radius Then
                        Return New HitSocketResult With {.Node = node, .Index = s, .IsOutput = True}
                    End If
                Next
                For s As Integer = 0 To definition.Inputs.Length - 1
                    If Distance(InputSocket(node, s), pt) <= radius Then
                        Return New HitSocketResult With {.Node = node, .Index = s, .IsOutput = False}
                    End If
                Next
            Next
            Return Nothing
        End Function

        Private Shared Function Distance(a As Point, b As Point) As Double
            Dim dx = a.X - b.X
            Dim dy = a.Y - b.Y
            Return Math.Sqrt(dx * dx + dy * dy)
        End Function

        Private Shared Function TopRounded(rect As Rect, radius As Double) As StreamGeometry
            Dim geometry = New StreamGeometry()
            Using ctx = geometry.Open()
                ctx.BeginFigure(New Point(rect.Left, rect.Top + radius), True, True)
                ctx.ArcTo(New Point(rect.Left + radius, rect.Top), New Size(radius, radius), 0, False, SweepDirection.Clockwise, True, False)
                ctx.LineTo(New Point(rect.Right - radius, rect.Top), True, False)
                ctx.ArcTo(New Point(rect.Right, rect.Top + radius), New Size(radius, radius), 0, False, SweepDirection.Clockwise, True, False)
                ctx.LineTo(New Point(rect.Right, rect.Top + HeaderHeight), True, False)
                ctx.LineTo(New Point(rect.Left, rect.Top + HeaderHeight), True, False)
            End Using
            geometry.Freeze()
            Return geometry
        End Function

        Private Shared Function Frozen(color As Color, Optional opacity As Double = 1.0) As Brush
            Dim b = New SolidColorBrush(color) With {.Opacity = opacity}
            b.Freeze()
            Return b
        End Function

        Private Shared Function ParseColor(hex As String) As Color
            Try
                Return CType(ColorConverter.ConvertFromString(hex), Color)
            Catch
                Return Color.FromRgb(&H4E, &H5C, &H6E)
            End Try
        End Function

        Private Shared Function Lighten(color As Color, amount As Double) As Color
            Return Color.FromRgb(
                CByte(Math.Clamp(color.R + (255 - color.R) * amount, 0, 255)),
                CByte(Math.Clamp(color.G + (255 - color.G) * amount, 0, 255)),
                CByte(Math.Clamp(color.B + (255 - color.B) * amount, 0, 255)))
        End Function

        Private Shared Function Desaturate(color As Color) As Color
            Dim grey = CByte((CInt(color.R) + CInt(color.G) + CInt(color.B)) / 3.0 * 0.6 + 40)
            Return Color.FromRgb(grey, grey, grey)
        End Function
    End Class

End Namespace
