Imports System.Diagnostics
Imports System.IO
Imports System.IO.Compression
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json
Imports System.Text.RegularExpressions

namespace Services

    Public NotInheritable Class RemoteReleaseInfo
        Public Property TagName As String = "VocalB1-beta"
        Public Property AssetName As String = "vocalb1-beta-win-x64.zip"
        Public Property DownloadUrl As String = String.Empty
        Public Property ShaSumsUrl As String = String.Empty
        Public Property SizeBytes As Long
        Public Property UpdatedAtUtc As DateTimeOffset
        Public Property AssetId As Long
        Public Property Notes As String = String.Empty
        Public Property HasUpdate As Boolean
    End Class

    Public NotInheritable Class UpdateState
        Public Property AssetId As Long
        Public Property UpdatedAtUtc As DateTimeOffset
        Public Property Sha256 As String = String.Empty
    End Class

    ''' <summary>
    ''' Checks GitHub Releases (API + HTML fallback) for the latest VocalB1-beta build,
    ''' verifies SHA256 when available, and applies a self-replacing PowerShell update.
    ''' </summary>
    Public Module GitHubUpdater

        Private Const RepoOwner As String = "Luo-Jacob"
        Private Const RepoName As String = "VocalB1-beta"
        Private Const ReleaseTag As String = "VocalB1-beta"
        Private Const ZipAssetName As String = "vocalb1-beta-win-x64.zip"

        Private ReadOnly Http As HttpClient = CreateClient()

        Private Function CreateClient() As HttpClient
            Dim c = New HttpClient With {.Timeout = TimeSpan.FromSeconds(30)}
            c.DefaultRequestHeaders.UserAgent.ParseAdd("VocalB1-beta-Updater/1.0")
            c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json")
            Return c
        End Function

        Private Function StateFilePath() As String
            Dim dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VocalB1")
            Return Path.Combine(dir, "update_state.json")
        End Function

        Public Function ReadLocalState() As UpdateState
            Try
                Dim p = StateFilePath()
                If File.Exists(p) Then
                    Return If(JsonSerializer.Deserialize(Of UpdateState)(File.ReadAllText(p)), New UpdateState())
                End If
            Catch
            End Try
            Return New UpdateState()
        End Function

        Public Sub SaveLocalState(state As UpdateState)
            Try
                Dim p = StateFilePath()
                Directory.CreateDirectory(Path.GetDirectoryName(p))
                File.WriteAllText(p, JsonSerializer.Serialize(state, New JsonSerializerOptions With {.WriteIndented = True}))
            Catch
            End Try
        End Sub

        Public Async Function CheckLatestAsync() As Task(Of RemoteReleaseInfo)
            Dim info = Await TryFetchFromApiAsync($"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/tags/{ReleaseTag}").ConfigureAwait(False)
            If info Is Nothing Then
                info = Await TryFetchFromApiAsync($"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest").ConfigureAwait(False)
            End If
            If info Is Nothing Then
                info = Await TryScrapeFromHtmlAsync().ConfigureAwait(False)
            End If
            If info Is Nothing OrElse String.IsNullOrWhiteSpace(info.DownloadUrl) Then
                Throw New InvalidOperationException("无法从 GitHub 获取最新 VocalB1-beta 发布信息。")
            End If

            Dim state = ReadLocalState()
            If state.UpdatedAtUtc <> DateTimeOffset.MinValue Then
                info.HasUpdate = (info.UpdatedAtUtc > state.UpdatedAtUtc.AddSeconds(5)) OrElse (info.AssetId > 0 AndAlso state.AssetId > 0 AndAlso info.AssetId <> state.AssetId)
            Else
                Dim exePath = Environment.ProcessPath
                If Not String.IsNullOrWhiteSpace(exePath) AndAlso File.Exists(exePath) AndAlso info.UpdatedAtUtc <> DateTimeOffset.MinValue Then
                    Dim localBuildUtc = New DateTimeOffset(File.GetLastWriteTimeUtc(exePath), TimeSpan.Zero)
                    info.HasUpdate = info.UpdatedAtUtc > localBuildUtc.AddMinutes(30)
                Else
                    info.HasUpdate = True
                End If
            End If

            Return info
        End Function

        Private Async Function TryFetchFromApiAsync(url As String) As Task(Of RemoteReleaseInfo)
            Try
                Using resp = Await Http.GetAsync(url).ConfigureAwait(False)
                    If Not resp.IsSuccessStatusCode Then Return Nothing
                    Dim json = Await resp.Content.ReadAsStringAsync().ConfigureAwait(False)
                    Using doc = JsonDocument.Parse(json)
                        Dim root = doc.RootElement
                        Dim info = New RemoteReleaseInfo With {
                            .TagName = If(root.TryGetProperty("tag_name", Nothing), root.GetProperty("tag_name").GetString(), ReleaseTag),
                            .Notes = If(root.TryGetProperty("body", Nothing), root.GetProperty("body").GetString(), String.Empty)
                        }
                        If root.TryGetProperty("assets", Nothing) Then
                            For Each asset In root.GetProperty("assets").EnumerateArray()
                                Dim name = asset.GetProperty("name").GetString()
                                Dim dl = asset.GetProperty("browser_download_url").GetString()
                                If String.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) Then
                                    info.ShaSumsUrl = dl
                                ElseIf String.Equals(name, ZipAssetName, StringComparison.OrdinalIgnoreCase) OrElse
                                       (String.IsNullOrEmpty(info.DownloadUrl) AndAlso name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) Then
                                    info.AssetName = name
                                    info.DownloadUrl = dl
                                    info.SizeBytes = If(asset.TryGetProperty("size", Nothing), asset.GetProperty("size").GetInt64(), 0)
                                    info.AssetId = If(asset.TryGetProperty("id", Nothing), asset.GetProperty("id").GetInt64(), 0)
                                    Dim dtStr As String = Nothing
                                    If asset.TryGetProperty("updated_at", Nothing) Then
                                        dtStr = asset.GetProperty("updated_at").GetString()
                                    ElseIf root.TryGetProperty("published_at", Nothing) Then
                                        dtStr = root.GetProperty("published_at").GetString()
                                    End If
                                    Dim dto As DateTimeOffset
                                    If Not String.IsNullOrWhiteSpace(dtStr) AndAlso DateTimeOffset.TryParse(dtStr, dto) Then
                                        info.UpdatedAtUtc = dto.ToUniversalTime()
                                    End If
                                End If
                            Next
                        End If
                        Return If(String.IsNullOrWhiteSpace(info.DownloadUrl), Nothing, info)
                    End Using
                End Using
            Catch
                Return Nothing
            End Try
        End Function

        Private Async Function TryScrapeFromHtmlAsync() As Task(Of RemoteReleaseInfo)
            Try
                Dim url = $"https://github.com/{RepoOwner}/{RepoName}/releases/expanded_assets/{ReleaseTag}"
                Using req = New HttpRequestMessage(HttpMethod.Get, url)
                    req.Headers.Accept.Clear()
                    req.Headers.Accept.ParseAdd("text/html")
                    Using resp = Await Http.SendAsync(req).ConfigureAwait(False)
                        If Not resp.IsSuccessStatusCode Then Return Nothing
                        Dim html = Await resp.Content.ReadAsStringAsync().ConfigureAwait(False)
                        Dim mZip = Regex.Match(html, $"href=""([^""]*?/releases/download/[^""]*?{Regex.Escape(ZipAssetName)})""", RegexOptions.IgnoreCase)
                        If Not mZip.Success Then
                            mZip = Regex.Match(html, "href=""([^""]*?/releases/download/[^""]*?\.zip)""", RegexOptions.IgnoreCase)
                        End If
                        If Not mZip.Success Then Return Nothing

                        Dim dl = mZip.Groups(1).Value
                        If dl.StartsWith("/") Then dl = "https://github.com" & dl
                        Dim info = New RemoteReleaseInfo With {
                            .TagName = ReleaseTag,
                            .AssetName = Path.GetFileName(dl),
                            .DownloadUrl = dl
                        }
                        Dim mSha = Regex.Match(html, "href=""([^""]*?/releases/download/[^""]*?SHA256SUMS\.txt)""", RegexOptions.IgnoreCase)
                        If mSha.Success Then
                            Dim sUrl = mSha.Groups(1).Value
                            If sUrl.StartsWith("/") Then sUrl = "https://github.com" & sUrl
                            info.ShaSumsUrl = sUrl
                        End If
                        Dim mTime = Regex.Match(html, "<relative-time[^>]*datetime=""([^""]+)""", RegexOptions.IgnoreCase)
                        Dim dto As DateTimeOffset
                        If mTime.Success AndAlso DateTimeOffset.TryParse(mTime.Groups(1).Value, dto) Then
                            info.UpdatedAtUtc = dto.ToUniversalTime()
                        End If
                        Return info
                    End Using
                End Using
            Catch
                Return Nothing
            End Try
        End Function

        Public Async Function DownloadAndPrepareUpdateAsync(info As RemoteReleaseInfo, progress As IProgress(Of Integer)) As Task(Of String)
            Dim workRoot = Path.Combine(Path.GetTempPath(), $"VocalB1_Update_{Guid.NewGuid():N}")
            Directory.CreateDirectory(workRoot)
            Dim zipPath = Path.Combine(workRoot, info.AssetName)

            Using dlClient = New HttpClient With {.Timeout = TimeSpan.FromMinutes(10)}
                dlClient.DefaultRequestHeaders.UserAgent.ParseAdd("VocalB1-beta-Updater/1.0")
                Using resp = Await dlClient.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(False)
                    resp.EnsureSuccessStatusCode()
                    Dim total = If(resp.Content.Headers.ContentLength, info.SizeBytes)
                    Using src = Await resp.Content.ReadAsStreamAsync().ConfigureAwait(False)
                        Using dst = File.Create(zipPath)
                            Dim buf = New Byte(81919) {}
                            Dim readTotal As Long = 0
                            Dim lastPct = -1
                            While True
                                Dim n = Await src.ReadAsync(buf, 0, buf.Length).ConfigureAwait(False)
                                If n <= 0 Then Exit While
                                Await dst.WriteAsync(buf, 0, n).ConfigureAwait(False)
                                readTotal += n
                                If total > 0 Then
                                    Dim pct = CInt(Math.Clamp(readTotal * 100L \ total, 0, 100))
                                    If pct <> lastPct Then
                                        lastPct = pct
                                        progress?.Report(pct)
                                    End If
                                End If
                            End While
                        End Using
                    End Using
                End Using
            End Using

            Dim zipHash As String
            Using sha = SHA256.Create()
                Using fs = File.OpenRead(zipPath)
                    zipHash = Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant()
                End Using
            End Using

            If Not String.IsNullOrWhiteSpace(info.ShaSumsUrl) Then
                Try
                    Dim sums = Await Http.GetStringAsync(info.ShaSumsUrl).ConfigureAwait(False)
                    Dim m = Regex.Match(sums, $"([0-9a-fA-F]{{64}})\s+\*?{Regex.Escape(info.AssetName)}")
                    If m.Success AndAlso Not String.Equals(m.Groups(1).Value, zipHash, StringComparison.OrdinalIgnoreCase) Then
                        Throw New InvalidDataException("更新包 SHA256 校验失败，已中止安装。")
                    End If
                Catch ex As InvalidDataException
                    Throw
                Catch
                End Try
            End If

            Dim extractDir = Path.Combine(workRoot, "extracted")
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles:=True)

            Dim exeFound = Directory.GetFiles(extractDir, "VocalB1.exe", SearchOption.AllDirectories).FirstOrDefault()
            If String.IsNullOrEmpty(exeFound) Then
                Throw New InvalidDataException("更新包中未找到 VocalB1.exe。")
            End If
            Dim sourceDir = Path.GetDirectoryName(exeFound)
            Dim targetDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)

            SaveLocalState(New UpdateState With {
                .AssetId = info.AssetId,
                .UpdatedAtUtc = info.UpdatedAtUtc,
                .Sha256 = zipHash
            })

            Dim scriptPath = Path.Combine(workRoot, "apply_update.ps1")
            Dim pid = Environment.ProcessId
            Dim targetExe = Path.Combine(targetDir, "VocalB1.exe")
            Dim sb = New StringBuilder()
            sb.AppendLine($"$pidToWait = {pid}")
            sb.AppendLine("try { Wait-Process -Id $pidToWait -Timeout 15 -ErrorAction SilentlyContinue } catch {}")
            sb.AppendLine("Start-Sleep -Milliseconds 600")
            sb.AppendLine($"Copy-Item -Path '{sourceDir.Replace("'", "''")}\*' -Destination '{targetDir.Replace("'", "''")}' -Recurse -Force")
            sb.AppendLine($"Start-Process -FilePath '{targetExe.Replace("'", "''")}' -WorkingDirectory '{targetDir.Replace("'", "''")}'")
            sb.AppendLine($"Remove-Item -Path '{workRoot.Replace("'", "''")}' -Recurse -Force -ErrorAction SilentlyContinue")
            File.WriteAllText(scriptPath, sb.ToString(), New UTF8Encoding(False))
            Return scriptPath
        End Function

        Public Sub LaunchUpdaterAndRestart(scriptPath As String)
            Process.Start(New ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File ""{scriptPath}""") With {
                .UseShellExecute = False,
                .CreateNoWindow = True
            })
        End Sub

    End Module

End Namespace
