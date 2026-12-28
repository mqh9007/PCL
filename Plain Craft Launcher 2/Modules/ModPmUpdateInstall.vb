Imports System.Globalization

Friend Module ModPmUpdateInstall

    Friend Const ApplyPmUpdateArgument As String = "--pm-apply-update"
    Private Const PmUpdateResultArgument As String = "--pm-update-result"
    Private Const StagePrefix As String = ".pcl-pm-update-"
    Private Const ReceiptFile As String = "update.json"
    Private Const ReadyFile As String = "started"
    Private Const FailureFile As String = "error.txt"

    Friend Sub DownloadAndRestartPm(Release As PmRelease)
        Dim Stage As String = Nothing
        Dim RestartScheduled As Boolean = False
        Try
            Using Current = Process.GetCurrentProcess()
                Dim Target = Current.MainModule.FileName
                If Not String.Equals(Path.GetFileName(Target), ReleaseAsset, StringComparison.OrdinalIgnoreCase) Then
                    Throw New IOException($"请先将启动器文件命名为 {ReleaseAsset}，再检查更新。")
                End If
                Dim InstallFolder = Path.GetDirectoryName(Target)
                Stage = Path.Combine(InstallFolder, StagePrefix & Guid.NewGuid().ToString("N"))
                Dim Incoming = Directory.CreateDirectory(Path.Combine(Stage, "incoming")).FullName
                Dim Package = Path.Combine(Incoming, ReleaseAsset)
                Dim Helper = Path.Combine(Stage, ReleaseAsset)
                Dim Task As New LoaderCombo(Of String)("下载 PCL 更新",
                    {New LoaderDownload("下载新版启动器", {New NetFile({"https://gh-proxy.com/" & Release.DownloadUrl, Release.DownloadUrl}, Package,
                                                              New FileChecker With {.ActualSize = Release.Size, .Hash = Release.Digest})})})
                Hint("正在下载 PCL 更新")
                RunInUiWait(
                Sub()
                    Task.Start(Package)
                    LoaderTaskbarAdd(Task)
                    FrmMain.BtnExtraDownload.ShowRefresh()
                    FrmMain.BtnExtraDownload.Ribble()
                End Sub)
                Task.WaitForExit(Package)
                VerifyPmPackage(Package, Release.Tag, Release.Size, Release.Digest)

                '保存完整事务信息，并复制当前已运行的启动器作为独立替换进程。
                File.Copy(Target, Helper)
                Dim Receipt As New JObject From {
                    {"version", Release.Tag}, {"notes", If(Release.Notes, "")}, {"size", Release.Size},
                    {"digest", Release.Digest}, {"previous", PmFileHash(Helper)}
                }
                File.WriteAllText(Path.Combine(Stage, ReceiptFile), Receipt.ToString(Newtonsoft.Json.Formatting.None))

                RunInUiWait(
                Sub()
                    If IsProgramEnding Then Return
                    If HasDownloadingTask() AndAlso MyMsgBox("还有下载任务尚未完成。现在更新将停止这些任务并重启 PCL。", "PCL 更新", "更新并重启", "取消") <> 1 Then Return
                    Dim Args = $"{ApplyPmUpdateArgument} {Current.Id.ToString(CultureInfo.InvariantCulture)} {Current.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture)}"
                    Using Installer = StartPmProcess(Helper, Args, InstallFolder)
                        RestartScheduled = True
                    End Using
                    FrmMain.EndProgram(False)
                End Sub)
            End Using
        Catch ex As Exception
            If Not ex.IsCanceled Then
                Logger.Warn(ex, "下载或准备 PM 更新失败")
                MyMsgBox("PCL 更新失败。" & vbCrLf & ex.Message, "PCL 更新", "确定", IsWarn:=True)
            End If
        Finally
            If Stage IsNot Nothing AndAlso Not RestartScheduled Then TryDeletePmStage(Stage)
        End Try
    End Sub

    '由更新目录内的临时进程调用。目标路径来自其父目录，命令行不接受文件路径。
    Friend Sub ApplyPmUpdate(Args As String())
        Dim Stage As String = Nothing
        Dim Target As String = Nothing
        Dim Backup As String = Nothing
        Dim ParentExited As Boolean = False
        Dim Replaced As Boolean = False
        Try
            Dim ProcessId As Integer
            Dim StartedAt As Long
            If Args.Length <> 3 OrElse Not Integer.TryParse(Args(1), ProcessId) OrElse ProcessId <= 0 OrElse
               Not Long.TryParse(Args(2), StartedAt) OrElse StartedAt <= 0 Then Throw New InvalidDataException("更新参数无效。")
            Using Current = Process.GetCurrentProcess()
                Stage = Path.GetDirectoryName(Current.MainModule.FileName)
            End Using
            Dim StageName = Path.GetFileName(Stage)
            If Not StageName.StartsWith(StagePrefix, StringComparison.Ordinal) OrElse
               Not Guid.TryParseExact(StageName.Substring(StagePrefix.Length), "N", Nothing) Then Throw New InvalidDataException("更新目录无效。")
            Dim InstallFolder = Path.GetDirectoryName(Stage)
            Target = Path.Combine(InstallFolder, ReleaseAsset)

            Dim OldProcess As Process = Nothing
            Try
                OldProcess = Process.GetProcessById(ProcessId)
            Catch ex As ArgumentException
                '旧进程在更新助手启动前已退出。
            End Try
            If OldProcess IsNot Nothing Then
                Using OldProcess
                    If Not OldProcess.HasExited AndAlso OldProcess.StartTime.ToUniversalTime().Ticks = StartedAt Then
                        Try
                            If Not String.Equals(OldProcess.MainModule.FileName, Target, StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException("更新目标与原进程不一致。")
                        Catch ex As InvalidOperationException When OldProcess.HasExited
                            '旧进程已在查询执行文件时退出。
                        End Try
                        If Not OldProcess.WaitForExit(30000) Then Throw New IOException("等待原启动器退出超时，请关闭后再试。")
                    End If
                End Using
            End If
            ParentExited = True

            Dim Receipt = JObject.Parse(File.ReadAllText(Path.Combine(Stage, ReceiptFile)))
            Dim Tag = Receipt.Value(Of String)("version")
            Dim Package = Path.Combine(Stage, "incoming", ReleaseAsset)
            If Not IsNewerPmTag(Tag) Then Throw New InvalidDataException("更新包版本没有高于当前版本。")
            VerifyPmPackage(Package, Tag, Receipt.Value(Of Long)("size"), Receipt.Value(Of String)("digest"))
            If Not String.Equals(PmFileHash(Target), Receipt.Value(Of String)("previous"), StringComparison.OrdinalIgnoreCase) Then
                Throw New InvalidDataException("原启动器已发生变化，请重新检查更新。")
            End If

            Backup = Path.Combine(Directory.CreateDirectory(Path.Combine(Stage, "previous")).FullName, ReleaseAsset)
            File.Replace(Package, Target, Backup)
            Replaced = True
            Using Updated = StartPmProcess(Target, $"--wait {PmUpdateResultArgument} {StageName}", InstallFolder)
                '若新进程在主窗体就绪前退出，恢复原版后重新启动。
                Dim Ready = Path.Combine(Stage, ReadyFile)
                For Attempt = 1 To 80
                    If File.Exists(Ready) Then Exit For
                    If Updated.WaitForExit(250) Then
                        If Not File.Exists(Ready) Then Throw New IOException("新版启动器未能完成启动。")
                        Exit For
                    End If
                Next
            End Using
        Catch ex As Exception
            Try
                If Replaced Then
                    File.Replace(Backup, Target, Nothing)
                ElseIf Backup IsNot Nothing AndAlso File.Exists(Backup) AndAlso Not File.Exists(Target) Then
                    File.Move(Backup, Target)
                End If
                If ParentExited AndAlso File.Exists(Target) Then
                    File.WriteAllText(Path.Combine(Stage, FailureFile), ex.Message)
                    Using Restored = StartPmProcess(Target, $"--wait {PmUpdateResultArgument} {Path.GetFileName(Stage)}", Path.GetDirectoryName(Target))
                    End Using
                    Return
                End If
            Catch RecoveryError As Exception
                MsgBox($"PCL 更新失败。{vbCrLf}{ex.Message}{vbCrLf}{RecoveryError.Message}{vbCrLf}更新目录：{Stage}", MsgBoxStyle.Critical, "PCL 更新")
                Return
            End Try
            MsgBox(ex.Message, MsgBoxStyle.Exclamation, "PCL 更新")
        End Try
    End Sub

    Friend Sub ShowPmUpdateResult()
        Dim Args = Environment.GetCommandLineArgs()
        If Args.Length <> 4 OrElse Args(1) <> "--wait" OrElse Args(2) <> PmUpdateResultArgument Then Return
        Dim Name = Args(3)
        If Not Name.StartsWith(StagePrefix, StringComparison.Ordinal) OrElse
           Not Guid.TryParseExact(Name.Substring(StagePrefix.Length), "N", Nothing) Then Return
        Dim Stage = Path.Combine(Path.GetDirectoryName(PathExe), Name)
        Try
            Dim Fault = Path.Combine(Stage, FailureFile)
            If File.Exists(Fault) Then
                MyMsgBox("未能完成 PCL 更新，已重新打开原版本。" & vbCrLf & File.ReadAllText(Fault), "PCL 更新", "确定", IsWarn:=True)
            Else
                Dim Receipt = JObject.Parse(File.ReadAllText(Path.Combine(Stage, ReceiptFile)))
                If Receipt.Value(Of String)("version") <> PmVersionName Then Return
                File.WriteAllText(Path.Combine(Stage, ReadyFile), "")
                MyMsgBox($"PCL 已更新至 {PmVersionName}。{vbCrLf}{vbCrLf}{FormatPmNotes(Receipt.Value(Of String)("notes"))}", "PCL 已更新", "确定",
                         BuildBody:=Function(Dialog) PmNotesView.Create("已成功安装以下版本。", PmVersionName, Receipt.Value(Of String)("notes")))
            End If
            RunInNewThread(
            Sub()
                '等待更新助手释放自身文件。就绪标记需保留到助手退出。
                For Attempt = 1 To 30
                    Try
                        File.Delete(Path.Combine(Stage, ReleaseAsset))
                        TryDeletePmStage(Stage)
                        Return
                    Catch ex As IOException
                        Thread.Sleep(500)
                    Catch ex As UnauthorizedAccessException
                        Thread.Sleep(500)
                    End Try
                Next
            End Sub, "PM Update Cleanup", ThreadPriority.BelowNormal)
        Catch ex As Exception
            Logger.Warn(ex, "读取 PM 更新结果失败")
        End Try
    End Sub

    Private Sub VerifyPmPackage(Package As String, Tag As String, Size As Long, Digest As String)
        If Size <= 0 OrElse Size > MaxPackageBytes OrElse Digest Is Nothing OrElse Not DigestPattern.IsMatch(Digest) OrElse
           New FileInfo(Package).Length <> Size OrElse Not String.Equals(PmFileHash(Package), Digest, StringComparison.OrdinalIgnoreCase) Then
            Throw New InvalidDataException("新版启动器未通过 SHA-256 或文件大小校验。")
        End If
        If Not String.Equals(FileVersionInfo.GetVersionInfo(Package).ProductVersion, Tag, StringComparison.Ordinal) Then
            Throw New InvalidDataException("新版启动器内的版本号与发行标签不一致。")
        End If
    End Sub

    Private Function PmFileHash(FileName As String) As String
        Return CryptographyUtils.ComputeFileHash(FileName, CryptographyUtils.HashMethod.Sha256)
    End Function

    Private Function StartPmProcess(FileName As String, Args As String, WorkFolder As String) As Process
        Dim Started = Process.Start(New ProcessStartInfo(FileName, Args) With {.UseShellExecute = False, .WorkingDirectory = WorkFolder})
        If Started Is Nothing Then Throw New IOException("无法启动 PCL 更新进程。")
        Return Started
    End Function

    Private Sub TryDeletePmStage(Stage As String)
        Try
            Directory.Delete(Stage, recursive:=True)
        Catch
            '启动器或杀毒软件仍占用更新文件时，保留此目录供恢复。
        End Try
    End Sub

End Module
