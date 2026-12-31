Imports System.ComponentModel
Imports System.Runtime.InteropServices
Imports System.Text.RegularExpressions
Imports System.Windows.Media.Animation

Public Class PageOtherTest
    Private InitializedForm As Boolean
    Private ReadOnly NameRule As New ValidateFileName With {.UseMinecraftCharCheck = True, .RequireParentFolderExists = False}
    Private SuggestedName As String = ""
    Private Shared ReadOnly Pending As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

    <DllImport("shell32.dll", ExactSpelling:=True)>
    Private Shared Function SHGetKnownFolderPath(ByRef Id As Guid, Flags As UInteger, Token As IntPtr, ByRef Output As IntPtr) As Integer
    End Function

    Private Shared Function DownloadsFolder() As String
        Dim Id As New Guid("374DE290-123F-4565-9164-39C4925E467B")
        Dim Output As IntPtr = IntPtr.Zero
        Try
            If SHGetKnownFolderPath(Id, 0UI, IntPtr.Zero, Output) = 0 Then Return Marshal.PtrToStringUni(Output).TrimEnd("\"c) & "\"
        Finally
            Marshal.FreeCoTaskMem(Output)
        End Try
        Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") & "\"
    End Function

    Private Sub MeLoaded() Handles Me.Loaded
        BtnCave.Visibility = If(CurrentRank >= DonationRank.Rank23, Visibility.Visible, Visibility.Collapsed)
        If InitializedForm Then Return
        TextDownloadUrl.ValidateRules.Add(New ValidateHttp())
        TextDownloadUrl.ValidateRules.Add(New ValidateExcept({"ftp://"}))
        TextDownloadUrl.ValidateRules.Add(New ValidateFunc(Function(s) If(ParseDownloadAddress(s) Is Nothing, "请输入文件直链。", "")))
        TextDownloadFolder.ValidateRules.Add(New ValidateFolderPath(True))
        TextDownloadName.ValidateRules.Add(NameRule)
        TextDownloadName.ValidateRules.Add(New ValidateFunc(Function(s) If(IsValidDownloadName(s), "", "文件名无效。")))
        TextDownloadFolder.Text = Settings.Get(Of String)("CacheDownloadFolder")
        If String.IsNullOrWhiteSpace(TextDownloadFolder.Text) OrElse
            TextDownloadFolder.Text = Paths.Base & "PCL\MyDownload\" Then TextDownloadFolder.Text = DownloadsFolder()
        InitializedForm = True
        TextDownloadUrl.Validate()
        TextDownloadFolder.Validate()
        FolderChanged()
        TextDownloadUrl.ForceShowAsSuccess()
        TextDownloadName.ForceShowAsSuccess()
    End Sub

    Private Sub FolderChanged() Handles TextDownloadFolder.TextChanged
        If Not InitializedForm Then Return
        NameRule.ParentFolder = If(TextDownloadFolder.IsValidated, TextDownloadFolder.Text, Nothing)
        TextDownloadName.Validate()
        RefreshDownloadButton()
    End Sub

    Private Sub DownloadUrlChanged() Handles TextDownloadUrl.TextChanged
        If Not InitializedForm Then Return
        Dim Address = ParseDownloadAddress(TextDownloadUrl.Text)
        Dim AutoFill = TextDownloadName.Text = "" OrElse TextDownloadName.Text = SuggestedName
        SuggestedName = If(Address Is Nothing, "", SuggestDownloadName(Address))
        If AutoFill Then TextDownloadName.Text = SuggestedName
        RefreshDownloadButton()
    End Sub

    Private Sub RefreshDownloadButton() Handles TextDownloadName.TextChanged
        If Not InitializedForm Then Return
        BtnDownloadOpen.IsEnabled = TextDownloadFolder.IsValidated
        BtnDownloadStart.IsEnabled = TextDownloadUrl.IsValidated AndAlso TextDownloadName.IsValidated AndAlso TextDownloadFolder.IsValidated
    End Sub

    Private Sub ChooseDownloadFolder() Handles BtnDownloadSelect.Click
        Dim Folder = Dialogs.SelectFolder("选择目标文件夹", False, If(TextDownloadFolder.IsValidated, TextDownloadFolder.Text, Nothing)).FirstOrDefault()
        If Folder Is Nothing Then Return
        TextDownloadFolder.Text = PathUtils.AddSlashSuffix(Folder)
        If TextDownloadFolder.IsValidated Then Settings.Set("CacheDownloadFolder", TextDownloadFolder.Text)
    End Sub

    Private Sub OpenDownloadFolder() Handles BtnDownloadOpen.Click
        Try
            Dim Folder = Directory.CreateDirectory(TextDownloadFolder.Text).FullName
            Settings.Set("CacheDownloadFolder", Folder)
            OpenExplorer(PathUtils.AddSlashSuffix(Folder))
        Catch ex As Exception
            Hint("无法打开保存文件夹：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub DownloadKeyDown(sender As Object, e As KeyEventArgs) Handles TextDownloadUrl.KeyDown
        If e.Key <> Key.Enter OrElse Not BtnDownloadStart.IsEnabled Then Return
        e.Handled = True
        DownloadFromForm()
    End Sub

    Private Sub DownloadFromForm() Handles BtnDownloadStart.Click
        If Not BtnDownloadStart.IsEnabled Then Return
        If Not BeginDownload(TextDownloadUrl.Text, TextDownloadName.Text, TextDownloadFolder.Text) Then Return
        Settings.Set("CacheDownloadFolder", TextDownloadFolder.Text)
        TextDownloadUrl.Clear()
        TextDownloadName.Clear()
        TextDownloadUrl.ForceShowAsSuccess()
        TextDownloadName.ForceShowAsSuccess()
        RefreshDownloadButton()
    End Sub

    Private Shared Function ParseDownloadAddress(Value As String) As Uri
        Dim Address As Uri = Nothing
        If Uri.TryCreate(If(Value, "").Trim(), UriKind.Absolute, Address) AndAlso
            (Address.Scheme = Uri.UriSchemeHttp OrElse Address.Scheme = Uri.UriSchemeHttps) AndAlso
            Not String.IsNullOrEmpty(Address.Host) Then Return Address
        Return Nothing
    End Function

    Private Shared Function IsValidDownloadName(FileName As String) As Boolean
        Return Not String.IsNullOrEmpty(FileName) AndAlso New ValidateFileName().Validate(FileName) = "" AndAlso
            Not Regex.IsMatch(FileName, "^(?:CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³]) *(?:\.|$)", RegexOptions.IgnoreCase)
    End Function

    Private Shared Function SuggestDownloadName(Address As Uri) As String
        Dim Name = Uri.UnescapeDataString(Address.Segments.Last())
        Return If(IsValidDownloadName(Name), Name, "下载文件")
    End Function

    Public Shared Sub StartCustomDownload(Url As String, FileName As String, Optional Folder As String = Nothing)
        BeginDownload(Url, FileName, Folder)
    End Sub

    Private Shared Function BeginDownload(Url As String, FileName As String, Folder As String) As Boolean
        Dim Address = ParseDownloadAddress(Url)
        If Address Is Nothing Then
            Hint("请输入有效的 HTTP 或 HTTPS 文件直链。", HintType.Red)
            Return False
        End If
        If Volatile.Read(Cleaning) <> 0 Then
            Hint("正在清理游戏垃圾，请稍后再下载。")
            Return False
        End If
        Dim Target As String = Nothing
        Dim Reserved As Boolean = False
        Try
            If Not IsValidDownloadName(FileName) Then FileName = SuggestDownloadName(Address)
            If String.IsNullOrWhiteSpace(Folder) Then
                Target = Dialogs.SaveFile("选择文件保存位置", FileName)
                If Target Is Nothing Then Return False
                Folder = Path.GetDirectoryName(Target)
                FileName = Path.GetFileName(Target)
            Else
                Folder = Path.GetFullPath(Folder.Replace("/", "\"))
                Target = Path.Combine(Folder, FileName)
                If File.Exists(Target) OrElse Directory.Exists(Target) Then
                    Hint("保存位置已有同名项目，请修改文件名。", HintType.Red)
                    Return False
                End If
            End If
            Directory.CreateDirectory(Folder)
            CheckPermissionWithException(PathUtils.AddSlashSuffix(Folder))
            SyncLock Pending
                Reserved = Pending.Add(Target)
            End SyncLock
            If Not Reserved Then
                Hint("该文件正在下载中。")
                Return False
            End If
            Logger.Info($"自定义下载文件名：{FileName}，目标：{Folder}")
            Dim Download As New LoaderCombo(Of String)($"自定义下载 ({GetUuid()}) 自定义下载文件：{FileName}",
                {New LoaderDownload("下载文件", {New NetFile({Address.AbsoluteUri}, Target)})}) With {
                    .OnStateChanged = Sub(Loader) DownloadState(Loader, Target)}
            Download.Start(Target)
            Reserved = False
            LoaderTaskbarAdd(Download)
            FrmMain.BtnExtraDownload.ShowRefresh()
            FrmMain.BtnExtraDownload.Ribble()
            Return True
        Catch ex As Exception
            Logger.Warn(ex, $"访问文件夹失败（{Folder}）")
            Hint($"无法开始下载（{Folder}）：{ex.Message}", HintType.Red)
            Return False
        Finally
            If Reserved Then
                SyncLock Pending
                    Pending.Remove(Target)
                End SyncLock
            End If
        End Try
    End Function

    Private Shared Sub DownloadState(Loader As LoaderBase, Target As String)
        If Loader.State < LoadState.Finished Then Return
        SyncLock Pending
            Pending.Remove(Target)
        End SyncLock
        Dim Name = Path.GetFileName(Target)
        Select Case Loader.State
            Case LoadState.Finished
                Hint(Name & " 完成！", HintType.Green)
            Case LoadState.Failed
                Logger.Error(Loader.Error, Name & " 下载失败", LogBehavior.Toast)
            Case LoadState.Canceled
                Hint(Name & " 已取消！")
                Return
        End Select
        Microsoft.VisualBasic.Interaction.Beep()
    End Sub

    Private Sub BtnJrrpClick() Handles BtnJrrp.Click
        Jrrp()
    End Sub

    Private Shared Function DailyScore(Day As Date, Machine As String) As Integer
        Dim First = $"asdfgbn{Day.DayOfYear}12#3$45{Day.Year}IUY".GetStableHashCode()
        Dim Second = $"QWERTY{Machine}0*8&6{Day.Day}kjhg".GetStableHashCode()
        Dim Raw = Math.Round(Math.Abs((First / 3 + Second / 3) / 527) Mod 1001)
        Return If(Raw >= 970, 100, CInt(Math.Round(Raw / 969 * 99)))
    End Function

    Public Shared Sub Jrrp()
        Dim Today = Date.Today
        Dim Changed = FrmMain.IsSystemTimeChanged
        Dim Title = If(Changed, "今日人品?", "今日人品")
        Dim Terms = "在查看结果前，请先同意以下附加使用条款：" & vbCrLf & vbCrLf &
            "1. 我知晓并了解 PCL 的今日人品功能完全没有出 Bug。" & vbCrLf &
            "2. PCL 不对使用本软件所间接造成的一切财产损失（如砸电脑等）等负责。"
        If MyMsgBox(Terms, "今日人品 - 附加使用条款", "同意并查看结果", "再见") <> 1 Then Return
        Dim Score = DailyScore(Today, If(Identify = "0000-0000-0000-0000", Environment.MachineName, Identify))
        Dim Suffix As String
        Select Case Score
            Case 100
                Suffix = "！100！100！！！！！"
                If ThemeUnlock(13) Then Suffix &= vbCrLf & "隐藏主题 欧皇彩 已解锁！"
            Case Is >= 98
                Suffix = "！差点就到 100 了呢……"
            Case Is >= 90
                Suffix = "！好评如潮！"
            Case Is >= 65
                Suffix = "！今天运气不错呢！"
            Case Is > 50
                Suffix = "！还行啦，还行啦。"
            Case 50
                Suffix = "！五五开……"
            Case Is >= 40
                Suffix = "！勉强还行吧……？"
            Case Is >= 20
                Suffix = "！呜……"
            Case Is >= 11
                Suffix = "？！不会吧……"
            Case Is >= 1
                Suffix = "……（是百分制哦）"
            Case Else
                Suffix = "？！"
        End Select
        MyMsgBox(If(Changed, "在这个时候，你的人品值会是：", "你今天的人品值是：") & Score & Suffix,
                 $"{Title} - {Today:yyyy/M/d}", "我知道了", IsWarn:=Score < 20)
    End Sub

    Private Shared MemoryBusy As Integer

    Private Sub MemoryClick() Handles BtnMemory.Click
        RunInNewThread(Sub() MemoryOptimize(True), "Memory Optimize")
    End Sub

    Public Shared Sub MemoryOptimize(ShowHint As Boolean)
        If Interlocked.CompareExchange(MemoryBusy, 1, 0) <> 0 Then
            If ShowHint Then Hint("内存优化尚未结束，请稍等！")
            Return
        End If
        Try
            Dim Delta As Long
            If WindowsUtils.HasAdminRole() Then
                Dim Before = CLng(My.Computer.Info.AvailablePhysicalMemory)
                MemoryOptimizeInternal(False)
                Delta = CLng(My.Computer.Info.AvailablePhysicalMemory) - Before
            Else
                If ShowHint Then Hint("没有管理员权限，将以命令行方式进行内存优化")
                Dim Result = RunAsAdmin("--memory")
                If Result < 0 Then Throw New InvalidOperationException("内存优化进程执行失败")
                Delta = CLng(Result) * 1024
            End If
            If ShowHint Then
                Dim Available = StringUtils.FormatByteSize(CLng(My.Computer.Info.AvailablePhysicalMemory))
                Dim ResultText = If(Delta > 0, "可用内存增加了 " & StringUtils.FormatByteSize(CLng(Delta * 0.8)), "已经优化到了最佳状态")
                Hint($"内存优化完成，{ResultText}，目前剩余内存 {Available}！", HintType.Green)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "内存优化失败")
            If ShowHint Then Hint(If(WindowsUtils.HasAdminRole(), "内存优化失败，请查看日志。", "获取管理员权限失败，请尝试右键 PCL，选择「以管理员身份运行」！"), HintType.Red)
        Finally
            Interlocked.Exchange(MemoryBusy, 0)
        End Try
    End Sub

    <StructLayout(LayoutKind.Sequential, Pack:=4)>
    Private Structure TokenPrivilege
        Public Count As Integer
        Public Luid As Long
        Public Attributes As Integer
    End Structure

    <DllImport("advapi32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Private Shared Function LookupPrivilegeValue(SystemName As String, Name As String, ByRef Luid As Long) As Boolean
    End Function

    <DllImport("advapi32.dll", SetLastError:=True)>
    Private Shared Function AdjustTokenPrivileges(Token As IntPtr, DisableAll As Boolean, ByRef Requested As TokenPrivilege,
                                                   Size As Integer, ByRef Previous As TokenPrivilege, ByRef Used As Integer) As Boolean
    End Function

    <DllImport("ntdll.dll")>
    Private Shared Function NtSetSystemInformation(InfoClass As Integer, ByRef Command As Integer, Size As Integer) As Integer
    End Function

    Public Shared Sub MemoryOptimizeInternal(ShowHint As Boolean)
        If Not WindowsUtils.HasAdminRole() Then Throw New UnauthorizedAccessException("请以管理员身份运行 PCL。")
        Using Identity = System.Security.Principal.WindowsIdentity.GetCurrent()
            Dim Requested As New TokenPrivilege With {.Count = 1, .Attributes = 2}
            Dim Previous As New TokenPrivilege()
            Dim Size = Marshal.SizeOf(Requested)
            Dim Used As Integer
            If Not LookupPrivilegeValue(Nothing, "SeProfileSingleProcessPrivilege", Requested.Luid) Then Throw New Win32Exception()
            Dim Granted = AdjustTokenPrivileges(Identity.Token, False, Requested, Size, Previous, Used)
            Dim Code = Marshal.GetLastWin32Error()
            If Not Granted OrElse Code <> 0 Then Throw New Win32Exception(Code)
            Try
                For Command As Integer = 2 To 4
                    Dim Status = NtSetSystemInformation(80, Command, 4)
                    If Status <> 0 Then Throw New InvalidOperationException($"系统内存清理失败（{Command}，0x{Status:X8}）")
                Next
            Finally
                If Previous.Count <> 0 AndAlso Not AdjustTokenPrivileges(Identity.Token, False, Previous, Size, Requested, Used) Then Throw New Win32Exception()
            End Try
        End Using
        If ShowHint Then Hint("内存优化完成！", HintType.Green)
    End Sub

    Private Shared Cleaning As Integer

    Private Sub ClearClick() Handles BtnClear.Click
        BtnClear.IsEnabled = False
        RunInNewThread(
            Sub()
                Try
                    RubbishClear()
                Finally
                    RunInUi(Sub() BtnClear.IsEnabled = True)
                End Try
            End Sub, "Clear PCL Cache")
    End Sub

    Private Shared Function CanClear() As Boolean
        If HasRunningMinecraft OrElse McLaunchLoader.State = LoadState.Loading Then
            Hint("请先关闭所有运行中的游戏！")
            Return False
        End If
        If HasDownloadingTask() OrElse McInstanceLock.IsAnyLocked Then
            Hint("请在所有下载任务完成后再来清理吧！")
            Return False
        End If
        Return True
    End Function

    Public Shared Sub RubbishClear()
        If Interlocked.Exchange(Cleaning, 1) <> 0 Then Return
        Try
            If Not CanClear() Then Return
            If McFolderListLoader.State <> LoadState.Finished Then McFolderListLoader.WaitForExit()
            Dim Count = Settings.Get(Of Integer)("HintClearRubbish")
            Dim CustomCache = Not PathUtils.IsSame(PathTemp, Path.Combine(Path.GetTempPath(), "PCL"))
            If Count < 2 OrElse CustomCache Then
                Dim Prompt = "即将清理所有 Minecraft 文件夹中的日志、崩溃报告、调试文件、临时本地库和 PCL 缓存。清理完成后需要关闭或重启 PCL。"
                If CustomCache Then Prompt &= vbCrLf & "自定义缓存位置：" & PathTemp & vbCrLf & "其中的 PCL 缓存将被删除，且无法恢复。"
                If MyMsgBox(Prompt, "清理游戏垃圾", "清理", "取消", IsWarn:=True) <> 1 Then Return
            End If
            If Not CanClear() Then Return
            For Each Root In McFolderList.Select(Function(Folder) Folder.Location).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
                If Not SafeFolder(Root) OrElse PathUtils.IsSame(Root, Path.GetPathRoot(Root)) Then Continue For
                If Not SafeFolder(Path.Combine(Root, "versions")) AndAlso Not Directory.Exists(Path.Combine(Root, "assets")) Then Continue For
                For Each EntryName As String In {".mixin.out", "crash-reports", "debug", "logs"}
                    ClearTree(Path.Combine(Root, EntryName))
                Next
                ClearNatives(Root)
                Dim Versions = Path.Combine(Root, "versions")
                If Not SafeFolder(Versions) Then Continue For
                For Each Version In Directory.GetDirectories(Versions)
                    If SafeFolder(Version) Then ClearNatives(Version)
                Next
            Next
            If SafeFolder(PathTemp) Then
                If CustomCache Then
                    ClearCustomCache(PathTemp)
                Else
                    For Each EntryName As String In {"Cache", "Download", "Help", "TaskTemp"}
                        ClearTree(Path.Combine(PathTemp, EntryName))
                    Next
                End If
            End If
            Dim ProgramCache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PCL")
            If SafeFolder(ProgramCache) Then
                ClearTree(Path.Combine(ProgramCache, "TaskTemp"))
                ClearTree(Path.Combine(ProgramCache, "natives"))
            End If
            If Count < 2 Then Settings.Set("HintClearRubbish", Count + 1)
            Dim Restart = MyMsgBox("垃圾已经清理好啦！", "清理完成", "关闭 PCL", "重启 PCL") = 2
            RunInUiWait(
                Sub()
                    If Not CanClear() Then Return
                    If Restart Then StartProcess(PathExe, "--wait")
                    FormMain.EndProgramForce()
                End Sub)
        Catch ex As Exception
            Logger.Error(ex, "清理垃圾失败", LogBehavior.Toast)
        Finally
            Interlocked.Exchange(Cleaning, 0)
        End Try
    End Sub

    Private Shared Function SafeFolder(Folder As String) As Boolean
        Return Directory.Exists(Folder) AndAlso (File.GetAttributes(Folder) And FileAttributes.ReparsePoint) = 0
    End Function

    Private Shared Sub ClearCustomCache(Root As String)
        '用户可能把缓存位置设在共享文件夹，只操作启动器生成的已知文件。
        Dim Cache = Path.Combine(Root, "Cache")
        If SafeFolder(Cache) Then
            For Each EntryName As String In {"LocalMod.json", "ModHash.ini", "ResourceTranslation.json"}
                Dim Item = Path.Combine(Cache, EntryName)
                If File.Exists(Item) AndAlso (File.GetAttributes(Item) And FileAttributes.ReparsePoint) = 0 Then File.Delete(Item)
            Next
        End If
        Dim Downloads = Path.Combine(Root, "Download")
        If Not SafeFolder(Downloads) Then Return
        For Each Item In Directory.GetFiles(Downloads, "*.tmp")
            If Regex.IsMatch(Path.GetFileName(Item), "^\d+_\d+_\d+\.tmp$") AndAlso
               (File.GetAttributes(Item) And FileAttributes.ReparsePoint) = 0 Then File.Delete(Item)
        Next
    End Sub

    Private Shared Sub ClearNatives(Root As String)
        For Each Folder In Directory.GetDirectories(Root, "*-natives")
            If Path.GetFileName(Folder).EndsWith("-natives", StringComparison.OrdinalIgnoreCase) Then ClearTree(Folder)
        Next
    End Sub

    Private Shared ReadOnly ProtectedFolders As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        "natives-windows-x86_64", "saves", "mods", "resourcepacks", "shaderpacks", "versions"
    }

    Private Shared Sub ClearTree(Folder As String)
        If Not SafeFolder(Folder) OrElse ProtectedFolders.Contains(Path.GetFileName(Folder)) Then Return
        If File.Exists(Path.Combine(Folder, "level.dat")) OrElse File.Exists(Path.Combine(Folder, "options.txt")) Then Return
        For Each ChildFolder As String In Directory.GetDirectories(Folder)
            ClearTree(ChildFolder)
        Next
        For Each Item In Directory.GetFiles(Folder)
            If (File.GetAttributes(Item) And FileAttributes.ReparsePoint) = 0 AndAlso
                Not String.Equals(Path.GetFileName(Item), "WailaErrorOutput.txt", StringComparison.OrdinalIgnoreCase) Then File.Delete(Item)
        Next
        If Not Directory.EnumerateFileSystemEntries(Folder).Any() Then Directory.Delete(Folder)
    End Sub

    Private Sub ShowPrank() Handles BtnClick.Click
        Dim Effects As New List(Of Integer) From {RandomInteger(0, 6)}
        If RandomInteger(0, 1) = 1 Then Effects.Add(RandomInteger(1, 6))
        If Date.Today.Month = 4 AndAlso Date.Today.Day = 1 Then Effects.Add(7)
        Dim Warning = "当暴露在点击确定后的场景时，有极小部分人群会引发癲痫。这种情形可能是由于某些未查出的癫病症状引起，即使该人员并没有患癫痫病史也有可能造成此类病症。如果您的家人或任何家庭成员曾有过类似症状，请在点击确定前咨询您的医生或医师。如果您在稍后出现任何症状，包括头晕、目眩、眼部或肌肉抽搐、失去意识、失去方向感、抽搐或出现任何自己无法控制的动作，请立即关闭 PCL 并咨询您的医生或医师。" & vbCrLf & vbCrLf &
            "这是最后的警告，是否继续操作？"
        If Effects.Contains(1) AndAlso MyMsgBox(Warning, "警告", "确定", "取消", IsWarn:=True) <> 1 Then Return
        Dim Confirmation = "PCL 作者不会受理由于点击千万别点造成的任何 Bug。" & vbCrLf & vbCrLf &
            "这是最后的警告，是否继续操作？"
        MyMsgBox(Confirmation, "警告", "确定", "确定", "确定", IsWarn:=True)
        Dim Back = FrmMain.PanBack
        '启动动画会清空 RenderTransform，彩蛋需要自己的可写变换组。
        Dim Group As New TransformGroup()
        If Effects.Any(Function(Id) Id = 2 OrElse (Id >= 4 AndAlso Id <= 6)) Then
            If Back.RenderTransform IsNot Nothing Then Group.Children.Add(Back.RenderTransform)
            Back.RenderTransform = Group
        End If
        For Each EffectId As Integer In Effects
            Select Case EffectId
                Case 0, 1
                    ThemeDontClick = EffectId + 1
                    ThemeRefresh()
                Case 2
                    Back.RenderTransformOrigin = New Point(1.25, 1.25)
                    Dim Flip = RandomInteger(0, 2)
                    Group.Children.Add(New ScaleTransform(If(Flip = 2, 1, -1), If(Flip = 0, 1, -1)))
                Case 3
                    FrmMain.IsSizeSaveable = False
                    Back.LayoutTransform = New ScaleTransform(2.5, 2.5)
                    FrmMain.Height = SystemParameters.WorkArea.Height - 200
                    FrmMain.Width = SystemParameters.WorkArea.Width - 200
                    FrmMain.Left = 0
                    FrmMain.Top = 0
                Case 4
                    Dim Scale As New ScaleTransform()
                    Group.Children.Add(Scale)
                    Dim Zoom As New DoubleAnimation(1, 0.15, TimeSpan.FromSeconds(5))
                    Scale.BeginAnimation(ScaleTransform.ScaleXProperty, Zoom)
                    Scale.BeginAnimation(ScaleTransform.ScaleYProperty, Zoom)
                Case 5
                    Dim Rotate As New RotateTransform()
                    Group.Children.Add(Rotate)
                    Rotate.BeginAnimation(RotateTransform.AngleProperty, New DoubleAnimation(0, 360, TimeSpan.FromSeconds(6)) With {.RepeatBehavior = RepeatBehavior.Forever})
                Case 6
                    Dim Move As New TranslateTransform()
                    Group.Children.Add(Move)
                    Move.BeginAnimation(TranslateTransform.XProperty, New DoubleAnimation(-60, 60, TimeSpan.FromSeconds(1.8)) With {.AutoReverse = True, .RepeatBehavior = RepeatBehavior.Forever})
                    Move.BeginAnimation(TranslateTransform.YProperty, New DoubleAnimation(-40, 40, TimeSpan.FromSeconds(1.3)) With {.AutoReverse = True, .RepeatBehavior = RepeatBehavior.Forever})
                Case 7
                    OpenWebsite("https://www.bilibili.com/video/BV1GJ411x7h7")
            End Select
        Next
        BtnClick.Visibility = Visibility.Collapsed
    End Sub

    Private IsCaveEnabled As Boolean = True
    Private LastMessage As String
    Private InitialCaveText As String

    Private Sub CaveClick() Handles CardCave.MouseLeftButtonUp
        If Not IsCaveEnabled OrElse BtnCave.IsMouseOver Then Return
        If InitialCaveText Is Nothing Then InitialCaveText = LabCave.Text
        Dim Message = GetRandomCave()
        For Attempt As Integer = 1 To 5
            If Message <> LastMessage Then Exit For
            Message = GetRandomCave()
        Next
        LastMessage = Message
        IsCaveEnabled = False
        LabCave.Text = Message
        Dim Steps As New List(Of AniData)
        For Each Delta In {-1.0, 1.0, -0.9, 0.9, -0.8, 0.8, -0.7, 0.7, -0.5, 0.5}
            Steps.Add(AaOpacity(LabCave, Delta, 20, 5, After:=True))
        Next
        Steps.Add(AaTextAppear(LabCave, TimePerText:=False, Time:=400, After:=True))
        Steps.Add(AaCode(Sub() IsCaveEnabled = True, After:=True))
        Steps.Add(AaCode(
            Sub()
                LabCave.Text = InitialCaveText
                LabCave.Opacity = 1
            End Sub, Delay:=Math.Max(1800, Message.Length * 90), After:=True))
        AniStart(Steps, "Cave")
    End Sub

    Private Sub ResetCave() Handles Me.Unloaded
        AniStop("Cave")
        If InitialCaveText IsNot Nothing Then LabCave.Text = InitialCaveText
        LabCave.Opacity = 1
        IsCaveEnabled = True
    End Sub

    Private Sub CaveSubmit() Handles BtnCave.Click
        OpenWebsite("https://jinshuju.net/f/esXHQF")
    End Sub

    Private Class ToolboxText
        Public Property Cave As String()()
        Public Property Clues As String()
        Public Property Hints As String()
    End Class

    Private Shared ReadOnly Messages As New Lazy(Of ToolboxText)(AddressOf LoadMessages)

    Private Shared Function LoadMessages() As ToolboxText
        Try
            Using Stream = GetType(PageOtherTest).Assembly.GetManifestResourceStream("PCL.Toolbox.json"),
                  Reader As New StreamReader(Stream, Encoding.UTF8)
                Dim Content = Newtonsoft.Json.JsonConvert.DeserializeObject(Of ToolboxText)(Reader.ReadToEnd())
                If Content.Cave.Length = 7 AndAlso Content.Cave.All(Function(Group) Group.Length > 0) AndAlso
                   Content.Clues.Length > 0 AndAlso Content.Hints.Length > 0 Then Return Content
                Throw New InvalidDataException("百宝箱语录分组缺失。")
            End Using
        Catch ex As Exception
            Logger.Warn(ex, "读取百宝箱语录失败")
            Return New ToolboxText With {
                .Cave = New String()() {New String() {"来硬的！", "钻石！"}},
                .Clues = {"回声洞能带来灵感！"},
                .Hints = {"在版本选择页面，右键某个版本也能进入版本设置页面！"}}
        End Try
    End Function

    Public Shared Function GetRandomCave() As String
        Dim Content = Messages.Value
        Dim Index = RandomInteger(0, Content.Cave.Length)
        If Index = Content.Cave.Length AndAlso RandomInteger(0, 1) = 1 Then Return GetRandomPresetHint()
        Dim Entries = If(Index = Content.Cave.Length, Content.Clues, Content.Cave(Index))
        Return Entries(RandomInteger(0, Entries.Length - 1))
    End Function

    Public Shared Function GetRandomHint() As String
        Try
            Dim FileName = Paths.Base & "PCL\hints.txt"
            If File.Exists(FileName) Then
                Dim Hints = File.ReadAllLines(FileName).Where(Function(Line) Not String.IsNullOrWhiteSpace(Line)).ToArray()
                If Hints.Length > 0 Then Return Hints(RandomInteger(0, Hints.Length - 1))
            End If
        Catch ex As Exception
            Logger.Warn(ex, "读取自定义启动提示失败")
        End Try
        Return GetRandomPresetHint()
    End Function

    Public Shared Function GetRandomPresetHint() As String
        Dim Presets = Messages.Value.Hints
        Return Presets(RandomInteger(0, Presets.Length - 1))
    End Function
End Class
