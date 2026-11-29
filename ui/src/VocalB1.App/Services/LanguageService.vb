Imports System.Globalization
Imports System.IO
Imports System.Runtime.CompilerServices
Imports System.Runtime.InteropServices
Imports System.Text.Json
Imports System.Text.RegularExpressions
Imports System.Windows
Imports System.Windows.Controls
Imports System.Windows.Data
Imports System.Windows.Media
Imports System.Windows.Media.Media3D
Imports System.Windows.Threading

Namespace Services

    ''' <summary>A language pack: Chinese source text → target-language translations.</summary>
    Public NotInheritable Class LanguagePack
        Public Property Code As String = "zh"

        Public Property Name As String = "中文"

        Public Property Entries As Dictionary(Of String, String) = New Dictionary(Of String, String)(StringComparer.Ordinal)

        Public ReadOnly Property IsSourceLanguage As Boolean
            Get
                Return String.Equals(Code, "zh", StringComparison.OrdinalIgnoreCase)
            End Get
        End Property
    End Class

    ''' <summary>
    ''' Loading, selecting and UI text replacement for language packs.
    ''' </summary>
    Public Module LanguageService

        Private Const SettingsFolderName As String = "VocalB1"
        Private Const SettingsFileName As String = "settings.json"
        Private Const LanguagesFolderName As String = "languages"

        Private ReadOnly JsonOptions As New JsonSerializerOptions With {
            .PropertyNameCaseInsensitive = True,
            .ReadCommentHandling = JsonCommentHandling.Skip,
            .AllowTrailingCommas = True
        }

        Private ReadOnly Packs As New Dictionary(Of String, LanguagePack)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly ExternalPaths As New List(Of String)()
        Private ReadOnly Originals As New ConditionalWeakTable(Of DependencyObject, Dictionary(Of DependencyProperty, String))()
        Private ReadOnly HookedDynamicNodes As New ConditionalWeakTable(Of DependencyObject, Object)()

        Private _languagesDirectory As String
        Private _initialized As Boolean
        Private _current As New LanguagePack With {.Code = "zh", .Name = "中文"}

        Public ReadOnly Property Current As LanguagePack
            Get
                Return _current
            End Get
        End Property

        Public Event Changed As EventHandler

        Public ReadOnly Property LanguagesDirectory As String
            Get
                Return If(_languagesDirectory, String.Empty)
            End Get
        End Property

        Public ReadOnly Property Available As IReadOnlyList(Of LanguagePack)
            Get
                Dim list = Packs.Values.ToList()
                list.Sort(Function(a, b)
                              If a.IsSourceLanguage <> b.IsSourceLanguage Then
                                  Return If(a.IsSourceLanguage, -1, 1)
                              End If
                              Return String.Compare(a.Name, b.Name, StringComparison.CurrentCulture)
                          End Function)
                Return list
            End Get
        End Property

        Public Sub Initialize(repositoryRoot As String)
            If _initialized Then Return
            _initialized = True

            _languagesDirectory = Path.Combine(repositoryRoot, LanguagesFolderName)
            LoadDirectory()

            Dim settings = ReadSettings()
            If settings.ExternalPacks IsNot Nothing Then
                For Each p In settings.ExternalPacks
                    LoadFile(p, remember:=False)
                Next
            End If

            Dim code = If(settings.Language, "zh")
            Dim saved As LanguagePack = Nothing
            Dim chinese As LanguagePack = Nothing
            If Packs.TryGetValue(code, saved) Then
                _current = saved
            ElseIf Packs.TryGetValue("zh", chinese) Then
                _current = chinese
            End If
        End Sub

        Public Function [Select](code As String) As Boolean
            Dim pack As LanguagePack = Nothing
            If Not Packs.TryGetValue(code, pack) OrElse (pack.Code = _current.Code AndAlso pack Is _current) Then
                Return False
            End If

            _current = pack
            SaveSettings()
            ApplyToWindows()
            RaiseEvent Changed(Nothing, EventArgs.Empty)
            Return True
        End Function

        Public Function Import(path As String, <Out> ByRef errorMessage As String) As LanguagePack
            errorMessage = Nothing
            Try
                Dim pack = LoadFile(path, remember:=True)
                If pack Is Nothing Then
                    errorMessage = "语言包缺少 code 字段。"
                    Return Nothing
                End If
                [Select](pack.Code)
                Return pack
            Catch ex As Exception
                errorMessage = ex.Message
                Return Nothing
            End Try
        End Function

        Public Function Translate(chinese As String) As String
            If String.IsNullOrEmpty(chinese) OrElse _current.IsSourceLanguage Then
                Return chinese
            End If

            Dim key = Normalize(chinese)
            Dim translated As String = Nothing
            Return If(_current.Entries.TryGetValue(key, translated), translated, chinese)
        End Function

        Public Function TranslateFormat(chinese As String, ParamArray args As Object()) As String
            Dim template = Translate(chinese)
            Try
                Return String.Format(CultureInfo.CurrentUICulture, template, args)
            Catch ex As FormatException
                Return template
            End Try
        End Function

        Public Sub ApplyToWindows()
            If Application.Current Is Nothing Then Return
            For Each w As Window In Application.Current.Windows
                Apply(w)
                Dim target = w
                w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Sub() Apply(target))
            Next
        End Sub

        Public Sub Apply(root As DependencyObject)
            If root Is Nothing Then Return
            Dim visited = New HashSet(Of DependencyObject)()
            Walk(root, visited)
        End Sub

        Private Sub HookDynamicSubtree(node As DependencyObject)
            Dim existing As Object = Nothing
            If HookedDynamicNodes.TryGetValue(node, existing) Then Return
            HookedDynamicNodes.Add(node, New Object())

            Dim pop = TryCast(node, System.Windows.Controls.Primitives.Popup)
            If pop IsNot Nothing Then
                AddHandler pop.Opened, Sub()
                                           If pop.Child IsNot Nothing Then
                                               Apply(pop.Child)
                                               pop.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Sub()
                                                                                                         If pop.Child IsNot Nothing Then Apply(pop.Child)
                                                                                                     End Sub)
                                           End If
                                       End Sub
            End If

            Dim tabs = TryCast(node, TabControl)
            If tabs IsNot Nothing Then
                AddHandler tabs.SelectionChanged, Sub()
                                                      tabs.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Sub() Apply(tabs))
                                                  End Sub
            End If
        End Sub

        Private Sub Walk(node As DependencyObject, visited As HashSet(Of DependencyObject))
            If node Is Nothing OrElse Not visited.Add(node) Then Return

            Dim w = TryCast(node, Window)
            If w IsNot Nothing Then Localize(w, Window.TitleProperty)

            Dim tb = TryCast(node, TextBlock)
            If tb IsNot Nothing Then Localize(tb, TextBlock.TextProperty)

            Dim hdr = TryCast(node, HeaderedContentControl)
            If hdr IsNot Nothing Then Localize(hdr, HeaderedContentControl.HeaderProperty)

            Dim hic = TryCast(node, HeaderedItemsControl)
            If hic IsNot Nothing Then Localize(hic, HeaderedItemsControl.HeaderProperty)

            Dim cc = TryCast(node, ContentControl)
            If cc IsNot Nothing Then Localize(cc, ContentControl.ContentProperty)

            Dim fe = TryCast(node, FrameworkElement)
            If fe IsNot Nothing Then
                LocalizeToolTip(fe)
                If fe.ContextMenu IsNot Nothing Then Walk(fe.ContextMenu, visited)
            End If

            Dim pop = TryCast(node, System.Windows.Controls.Primitives.Popup)
            If pop IsNot Nothing Then
                HookDynamicSubtree(pop)
                If pop.Child IsNot Nothing Then
                    Walk(pop.Child, visited)
                End If
            End If

            Dim tabs = TryCast(node, TabControl)
            If tabs IsNot Nothing Then
                HookDynamicSubtree(tabs)
            End If

            For Each child In LogicalTreeHelper.GetChildren(node)
                Dim dep = TryCast(child, DependencyObject)
                If dep IsNot Nothing Then Walk(dep, visited)
            Next

            If TypeOf node Is Visual OrElse TypeOf node Is Visual3D Then
                Dim count = VisualTreeHelper.GetChildrenCount(node)
                For i As Integer = 0 To count - 1
                    Dim vChild = VisualTreeHelper.GetChild(node, i)
                    If vChild IsNot Nothing Then Walk(vChild, visited)
                Next
            End If
        End Sub

        Private Sub Localize(owner As DependencyObject, prop As DependencyProperty)
            If BindingOperations.IsDataBound(owner, prop) Then Return

            Dim currentText = TryCast(owner.GetValue(prop), String)
            If String.IsNullOrWhiteSpace(currentText) Then Return

            Dim origMap = Originals.GetOrCreateValue(owner)
            Dim original As String = Nothing
            If Not origMap.TryGetValue(prop, original) Then
                original = currentText
                origMap(prop) = original
            End If

            Dim translated = Translate(original)
            If Not String.Equals(currentText, translated, StringComparison.Ordinal) Then
                owner.SetValue(prop, translated)
            End If
        End Sub

        Private Sub LocalizeToolTip(element As FrameworkElement)
            If BindingOperations.IsDataBound(element, FrameworkElement.ToolTipProperty) Then Return

            Dim currentText As String = Nothing
            If TypeOf element.ToolTip Is String Then
                currentText = CType(element.ToolTip, String)
            Else
                Dim tipObj = TryCast(element.ToolTip, ToolTip)
                If tipObj IsNot Nothing AndAlso TypeOf tipObj.Content Is String Then
                    currentText = CType(tipObj.Content, String)
                End If
            End If

            If String.IsNullOrWhiteSpace(currentText) Then Return

            Dim origMap = Originals.GetOrCreateValue(element)
            Dim original As String = Nothing
            If Not origMap.TryGetValue(FrameworkElement.ToolTipProperty, original) Then
                original = currentText
                origMap(FrameworkElement.ToolTipProperty) = original
            End If

            Dim translated = Translate(original)
            Dim tip = TryCast(element.ToolTip, ToolTip)
            If tip IsNot Nothing Then
                tip.Content = translated
            ElseIf Not String.Equals(currentText, translated, StringComparison.Ordinal) Then
                element.ToolTip = translated
            End If
        End Sub

        Private Sub LoadDirectory()
            If _languagesDirectory Is Nothing OrElse Not Directory.Exists(_languagesDirectory) Then Return
            For Each filePath In Directory.EnumerateFiles(_languagesDirectory, "*.json")
                Try
                    LoadFile(filePath, remember:=False)
                Catch
                End Try
            Next
        End Sub

        Private Function LoadFile(filePath As String, remember As Boolean) As LanguagePack
            If Not File.Exists(filePath) Then Return Nothing

            Dim fullPath = Path.GetFullPath(filePath)
            Dim json = File.ReadAllText(fullPath)
            Dim dto = JsonSerializer.Deserialize(Of PackFile)(json, JsonOptions)
            If dto Is Nothing OrElse String.IsNullOrWhiteSpace(dto.Code) Then Return Nothing

            Dim entries = New Dictionary(Of String, String)(StringComparer.Ordinal)
            If dto.Entries IsNot Nothing Then
                For Each kv In dto.Entries
                    If Not String.IsNullOrWhiteSpace(kv.Key) AndAlso Not String.IsNullOrEmpty(kv.Value) Then
                        entries(Normalize(kv.Key)) = kv.Value
                    End If
                Next
            End If

            Dim pack = New LanguagePack With {
                .Code = dto.Code.Trim(),
                .Name = If(String.IsNullOrWhiteSpace(dto.Name), dto.Code.Trim(), dto.Name.Trim()),
                .Entries = entries
            }
            Packs(pack.Code) = pack

            If remember AndAlso Not ExternalPaths.Contains(fullPath, StringComparer.OrdinalIgnoreCase) Then
                ExternalPaths.Add(fullPath)
            End If

            Return pack
        End Function

        Private Function ReadSettings() As SettingsFile
            Dim path = SettingsPath
            If path Is Nothing OrElse Not File.Exists(path) Then Return New SettingsFile()
            Try
                Return If(JsonSerializer.Deserialize(Of SettingsFile)(File.ReadAllText(path), JsonOptions), New SettingsFile())
            Catch
                Return New SettingsFile()
            End Try
        End Function

        Private Sub SaveSettings()
            Dim filePath = SettingsPath
            If filePath Is Nothing Then Return
            Try
                Directory.CreateDirectory(Path.GetDirectoryName(filePath))
                Dim settings = New SettingsFile With {
                    .Language = _current.Code,
                    .ExternalPacks = New List(Of String)(ExternalPaths)
                }
                File.WriteAllText(filePath, JsonSerializer.Serialize(settings, New JsonSerializerOptions With {.WriteIndented = True}))
            Catch
            End Try
        End Sub

        Private ReadOnly Property SettingsPath As String
            Get
                Dim folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                Return If(String.IsNullOrEmpty(folder), Nothing, Path.Combine(folder, SettingsFolderName, SettingsFileName))
            End Get
        End Property

        Private Function Normalize(value As String) As String
            Return Regex.Replace(value, "\s+", " ").Trim()
        End Function

        Private NotInheritable Class PackFile
            Public Property Code As String
            Public Property Name As String
            Public Property Entries As Dictionary(Of String, String)
        End Class

        Private NotInheritable Class SettingsFile
            Public Property Language As String
            Public Property ExternalPacks As List(Of String)
        End Class

    End Module

End Namespace
