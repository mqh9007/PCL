Imports System.ComponentModel
Imports System.Runtime.InteropServices
Imports System.Text.RegularExpressions
Imports System.Windows.Media.Animation

Public Class PageOtherTest
    Private InitializedForm As Boolean
    Private ReadOnly NameRule As New ValidateFileName With {.UseMinecraftCharCheck = True, .RequireParentFolderExists = False}
    Private SuggestedName As String = ""
    Private Shared ReadOnly Pending As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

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
        If String.IsNullOrWhiteSpace(TextDownloadFolder.Text) Then TextDownloadFolder.Text = Paths.Base & "PCL\MyDownload\"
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
        If MyMsgBox("1. 分数仅供娱乐，请勿据此挑战苦力怕。" & vbCrLf & "2. 如果分数太低，明天再来试试！",
                    Title & " - 附加使用条款", "同意并查看结果", "再见") <> 1 Then Return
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
                 $"{Title} - {Today:yyyy/M/d}", IsWarn:=Score < 20)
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
                If Not SafeFolder(Root) Then Continue For
                For Each Name In {".mixin.out", "crash-reports", "debug", "logs"}
                    ClearTree(Path.Combine(Root, Name))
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
                    For Each Name In {"Cache", "Download", "Help", "TaskTemp"}
                        ClearTree(Path.Combine(PathTemp, Name))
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
            For Each Name In {"LocalMod.json", "ModHash.ini", "ResourceTranslation.json"}
                Dim Item = Path.Combine(Cache, Name)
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

    Private Shared Sub ClearTree(Folder As String)
        If Not SafeFolder(Folder) OrElse String.Equals(Path.GetFileName(Folder), "natives-windows-x86_64", StringComparison.OrdinalIgnoreCase) Then Return
        For Each Child In Directory.GetDirectories(Folder)
            ClearTree(Child)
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
        If Effects.Contains(1) AndAlso MyMsgBox("接下来可能出现快速变色。对闪光敏感或有光敏性癫痫病史的玩家请取消。",
            "警告", "确定", "取消", IsWarn:=True) <> 1 Then Return
        MyMsgBox("PCL 作者不会受理由于点击千万别点造成的任何 Bug。" & vbCrLf & "这是最后的警告，是否继续操作？", "警告", "确定", "确定", "确定", IsWarn:=True)
        Dim Back = FrmMain.PanBack
        Dim Group = DirectCast(Back.RenderTransform, TransformGroup)
        For Each Effect In Effects
            Select Case Effect
                Case 0, 1
                    ThemeDontClick = Effect + 1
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
        If Not IsCaveEnabled Then Return
        If InitialCaveText Is Nothing Then InitialCaveText = LabCave.Text
        Dim Message = GetRandomCave()
        If Message = LastMessage Then Message = GetRandomCave()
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
            End Sub, Delay:=1800, After:=True))
        AniStart(Steps, "Cave")
    End Sub

    Private Sub CaveSubmit() Handles BtnCave.Click
        OpenWebsite("https://jinshuju.net/f/esXHQF")
    End Sub

    '每组按主题组合为 100 条短句，矿洞组另有 5 条独立留言。
    Private Shared ReadOnly CaveGroups As String()() = {
        MakeGroup("木屋|城堡|地堡|树屋|农舍|钟楼|灯塔|小镇|花园|水族馆",
                  "开工了！|终于有门了。|的屋顶明天再修。|的设计图在我脑子里。|的预算全换成了楼梯。|里还缺一张床。|的名字就叫临时基地。|怎么又没对齐？|的夜景值得一看。|竣工之日，就是搬家之时。"),
        MakeGroup("矿洞深处|岩浆旁边|废弃矿井里|钻石矿前|峡谷底部|地下湖边|溶洞尽头|基岩上方|紫晶洞外|地牢门口",
                  "，我用完了火把。|，传来了熟悉的嘶嘶声。|，镐子只剩一点耐久。|，这条路好像来过。|，谁放了个工作台？|，我终于想起要记坐标。|，背包又满了。|，我和队友走散了。|，一只蝙蝠吓了我一跳。|，我决定原路返回。").Concat({"来硬的！", "钻石！", "向下挖？先等等。", "铁镐下班了。", "挖了两组石头，终于找到煤了。"}).ToArray(),
        MakeGroup("村民|猫|狐狸|雪傀儡|骆驼|铁傀儡|小鸡|鹦鹉|熊猫|蜜蜂",
                  "正在围观我的施工现场。|好像知道我的秘密。|抢走了镜头。|又来串门了。|也想坐矿车吗？|发现了通往厨房的捷径。|成了村里的吉祥物。|比我先到家。|今天看起来很忙。|把这里当成自己家了。"),
        MakeGroup("红石门|自动农场|物品分类机|刷石机|矿车站|活塞电梯|自动熔炉|音乐盒|红石时钟|隐藏楼梯",
                  "又卡住了。|的开关在哪？|只在测试服正常工作。|居然一次就成功了。|的说明书被我弄丢了。|旁边请勿放水。|的维护费用是两组红石。|的声音传遍了整个村庄。|明天就能完工，大概吧。|是队友留给我的谜题。"),
        MakeGroup("远方的雪山|海上的孤岛|村口的大树|丛林里的神庙|沙漠里的水井|海底的遗迹|林地府邸|远处的蘑菇岛|繁花森林|冰山之间的小船",
                  "，我把它画在了地图上。|，下次带朋友来看看。|，适合当作旅行的终点。|，原来就在出生点附近。|，让我想起第一个存档。|，我在这里看过日出。|，值得多留一张截图。|，回家时还会路过吗？|，坐标记在了哪本书里？|，又是新旅程的起点。"),
        MakeGroup("队长|建筑师|矿工|农夫|探险家|驯兽师|钓鱼佬|红石工程师|新来的队友|服主",
                  "说再玩五分钟。|问谁拿走了最后一块面包。|在出生点留下了一块告示牌。|正在给工具取名。|忘了自己在哪张床上睡过。|还没学会停好鞘翅。|决定在海上修铁路。|偷偷给大家准备了蛋糕。|把集合地点定在了下界。|正在寻找失踪的工作台。"),
        MakeGroup("一颗末影珍珠|一桶水|一条河豚|一块泥土|一张地图|一本附魔书|一把木剑|一支火把|一颗金苹果|一枚指南针",
                  "，这是我全部的家当。|，要不要带上它？|，在箱子最底下找到了！|，听说是村里的传家宝。|，这是队友送我的见面礼。|，先放进末影箱吧。|，怎么会在副手里？|，占据了背包最后一个格子。|，该给它展示框了。|，纪念我的第一次远行。")
    }

    Private Shared Function MakeGroup(Subjects As String, Endings As String) As String()
        Return (From Subject In Subjects.Split("|"c)
                From Ending In Endings.Split("|"c)
                Select Subject & Ending).ToArray()
    End Function

    Private Shared ReadOnly Clues As String() = {
        "ASCII 总是三位数", "从罗马开始", "OBSIDIAN！", "深蓝色的极客！", "灰色是个谎言", "隐藏的颜色藏在哪里？",
        "留意愚人节。", "试着读出数字背后的字母。", "每三个数字分一组。", "颜色也有自己的名字。",
        "罗马数字里，X 是十。", "字母 A 的编号是 065。", "空格也占一位。", "有的惊喜要靠运气。", "看看主题的提示。",
        "今天能拿到满分吗？", "再点一次试试。", "有些线索藏在工具提示里。", "罗马数字里，V 是五。", "蓝色和黑色之间藏着什么？",
        "红石信号最多十五级。", "两个十六进制数可以表示一个字节。", "翻翻个性化设置。", "别忘了大小写。", "黑曜石需要钻石镐。",
        "罗马数字里，I 是一。", "从 0 开始数。", "字母 Z 的编号是 090。", "彩虹里有几种颜色？", "等到明天再测一次人品。"
    }

    Private Shared ReadOnly Presets As String() = {
        "使用 --memory 参数启动 PCL 可以静默执行内存优化。",
        "在版本选择页面右键点击版本，可以进入版本设置。",
        "在 PCL 文件夹中创建 hints.txt，每行写一条自己的启动提示。",
        "按 F3 可以查看坐标。", "记下基地坐标，再出发探险。", "在主世界走八格，相当于在下界走一格。",
        "在下界使用床会引发爆炸。", "末影箱里的物品可以在另一只末影箱中取出。", "在工作台里放入原木，可以制作木板。",
        "按 F2 可以截图。", "按 F5 可以切换视角。", "按 F1 可以隐藏游戏界面。",
        "先备份存档，再尝试更换游戏版本。", "联机前记得核对游戏版本和模组加载器。", "版本隔离可以让不同版本分别管理存档和模组。",
        "在 Mod 管理中可以暂时禁用模组。", "在下载任务里可以查看文件进度。", "用铁砧给工具起个名字吧。",
        "在洞穴的一侧放火把，回程时就能辨认方向。", "盾牌可以挡住骷髅射来的箭。", "带上备用镐再下矿。",
        "剪刀可以采集树叶。", "潜行时更容易在方块边缘搭桥。", "在炼药锅里装水可以给皮革盔甲洗色。",
        "南瓜可以雕刻成南瓜头。", "水桶是高空作业的好帮手。", "按 F 可以交换主手与副手物品。",
        "游戏启动失败时，可以先查看崩溃报告。", "资源包可以改变游戏的外观和声音。", "联机模组列表可以在「设置 → 其他」中编辑。",
        "按 F12 可以临时显示 PCL 隐藏的功能。"
    }

    Public Shared Function GetRandomCave() As String
        Dim Group = RandomInteger(0, 7)
        Dim Result As String
        If Group = 7 Then
            Result = If(RandomInteger(0, 1) = 0, Clues(RandomInteger(0, Clues.Length - 1)), GetRandomPresetHint())
        Else
            Dim Entries = CaveGroups(Group)
            Result = Entries(RandomInteger(0, Entries.Length - 1))
        End If
        Return Result.Replace(vbCrLf, vbLf)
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
        Return Presets(RandomInteger(0, Presets.Length - 1))
    End Function
End Class
