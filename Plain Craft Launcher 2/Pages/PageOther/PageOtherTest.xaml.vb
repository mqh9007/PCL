Imports System.ComponentModel
Imports System.Globalization
Imports System.Runtime.InteropServices
Imports System.Text.RegularExpressions

Public Class PageOtherTest

    Private Shared ReadOnly CaveMessages As String() = {
        "今天也给自己留一点搭方块的时间吧。",
        "第一次走过的路，可以在岔路口放一支火把。",
        "地图是自己走出来的，基地是慢慢搭起来的。",
        "在刷怪前，先看看背包里的食物够不够。",
        "不赶路的时候，试着看看方块世界的日落。"
    }
    Private Shared ReadOnly LaunchHints As String() = {
        "按 F3 可以查看坐标。需要记录基地位置时，这个快捷键很有用。",
        "游戏版本可以使用独立的文件夹，便于分别管理 Mod 和存档。",
        "联机遇到版本不匹配时，先检查游戏版本和模组加载器。",
        "下载资源时，可以在任务栏中查看进度。"
    }

    Private SuggestedName As String = ""
    Private FormDownload As LoaderCombo(Of String)

    Private Sub LoadDownloadForm() Handles Me.Loaded
        If String.IsNullOrWhiteSpace(TextDownloadFolder.Text) Then
            TextDownloadFolder.Text = Path.Combine(Paths.Base, "PCL", "MyDownload") & Path.DirectorySeparatorChar
        End If
    End Sub

    Private Sub DownloadUrlChanged() Handles TextDownloadUrl.TextChanged
        If TextDownloadName Is Nothing Then Return
        Dim Address = ParseDownloadAddress(TextDownloadUrl.Text)
        Dim UseSuggestion = TextDownloadName.Text = "" OrElse TextDownloadName.Text = SuggestedName
        SuggestedName = If(Address Is Nothing, "", SuggestDownloadName(Address))
        If UseSuggestion Then TextDownloadName.Text = SuggestedName
        RefreshDownloadButton()
    End Sub

    Private Sub RefreshDownloadButton() Handles TextDownloadName.TextChanged, TextDownloadFolder.TextChanged
        If BtnDownload Is Nothing Then Return
        BtnDownload.IsEnabled = (FormDownload Is Nothing OrElse FormDownload.State <> LoadState.Loading) AndAlso
            ParseDownloadAddress(TextDownloadUrl.Text) IsNot Nothing AndAlso
            Not String.IsNullOrWhiteSpace(TextDownloadFolder.Text) AndAlso IsValidDownloadName(TextDownloadName.Text)
    End Sub

    Private Sub ChooseDownloadFolder() Handles BtnChooseFolder.Click
        Dim Folder = Dialogs.SelectFolder("选择保存文件夹", False, TextDownloadFolder.Text.Trim()).FirstOrDefault()
        If Folder IsNot Nothing Then TextDownloadFolder.Text = PathUtils.AddSlashSuffix(Folder)
    End Sub

    Private Function GetDownloadFolder() As String
        Dim Folder = TextDownloadFolder.Text.Trim()
        If Not Regex.IsMatch(Folder, "^(?:[a-zA-Z]:[\\/]|\\\\[^?.\\])") Then
            Throw New ArgumentException("请输入完整的保存文件夹路径。")
        End If
        Return Path.GetFullPath(Folder)
    End Function

    Private Sub OpenDownloadFolder() Handles BtnOpenFolder.Click
        Try
            Dim Folder = Directory.CreateDirectory(GetDownloadFolder()).FullName
            OpenExplorer(PathUtils.AddSlashSuffix(Folder))
        Catch ex As Exception
            Hint("无法打开保存文件夹：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub DownloadFromForm() Handles BtnDownload.Click
        If Not BtnDownload.IsEnabled Then Return
        Try
            Dim Target = Path.Combine(GetDownloadFolder(), TextDownloadName.Text)
            If File.Exists(Target) OrElse Directory.Exists(Target) Then
                Hint("保存位置已有同名项目，请修改文件名。", HintType.Red)
                Return
            End If
            FormDownload = QueueCustomDownload(ParseDownloadAddress(TextDownloadUrl.Text), Target, AddressOf RefreshDownloadButton)
            RefreshDownloadButton()
        Catch ex As Exception
            Logger.Warn(ex, "启动自定义下载失败")
            Hint("无法开始自定义下载：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub ShowCaveMessage() Handles ItemCave.Click
        Dim Message As String
        Do
            Message = GetRandomCave()
        Loop While Message = ItemCave.Title
        ItemCave.Title = Message
    End Sub

    Private Sub ShowPrank() Handles BtnPrank.Click
        MyMsgBox("你还是点开了。今天的好奇心任务已完成！", "千万别点")
    End Sub

    Private Shared Function ParseDownloadAddress(Value As String) As Uri
        Dim Address As Uri = Nothing
        If Uri.TryCreate(If(Value, "").Trim(), UriKind.Absolute, Address) AndAlso
            (Address.Scheme = Uri.UriSchemeHttp OrElse Address.Scheme = Uri.UriSchemeHttps) AndAlso
            Not String.IsNullOrEmpty(Address.Host) Then Return Address
        Return Nothing
    End Function

    Private Shared Function IsValidDownloadName(FileName As String) As Boolean
        Return Not String.IsNullOrEmpty(FileName) AndAlso New ValidateFileName("文件名", False).Validate(FileName) = "" AndAlso
            Not Regex.IsMatch(FileName, "^(?:CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³]) *(?:\.|$)", RegexOptions.IgnoreCase)
    End Function

    Private Shared Function SuggestDownloadName(Address As Uri) As String
        Dim Name = Uri.UnescapeDataString(Address.Segments.Last())
        Return If(IsValidDownloadName(Name), Name, "下载文件")
    End Function

    Public Shared Sub StartCustomDownload(Url As String, FileName As String, Optional Folder As String = Nothing)
        Dim Address = ParseDownloadAddress(Url)
        If Address Is Nothing Then
            Hint("请输入有效的 HTTP 或 HTTPS 文件直链。", HintType.Red)
            Return
        End If

        Try
            If Not IsValidDownloadName(FileName) Then FileName = SuggestDownloadName(Address)
            Dim Target = Dialogs.SaveFile("选择保存位置", FileName, Folder)
            If Target IsNot Nothing Then QueueCustomDownload(Address, Target)
        Catch ex As Exception
            Logger.Warn(ex, "启动自定义下载失败")
            Hint("无法开始自定义下载：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Shared Function QueueCustomDownload(Address As Uri, Target As String,
                                                Optional StateChanged As Action = Nothing) As LoaderCombo(Of String)
        Dim Download As New LoaderCombo(Of String)("自定义下载：" & Path.GetFileName(Target),
            {New LoaderDownload("下载文件", {New NetFile({Address.AbsoluteUri}, Target)})}) With {
                .OnStateChanged =
                Sub(Loader)
                    LoaderStateChangedHintOnly(Loader)
                    If StateChanged IsNot Nothing Then RunInUi(StateChanged)
                End Sub}
        Download.Start(Target)
        LoaderTaskbarAdd(Download)
        FrmMain.BtnExtraDownload.ShowRefresh()
        FrmMain.BtnExtraDownload.Ribble()
        Return Download
    End Function

    Public Shared Sub Jrrp()
        Dim DateKey = Date.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        Dim Score = (DateKey & Environment.MachineName).GetStableHashCode() Mod 101UL
        MyMsgBox($"今日人品：{Score} / 100", "今日人品")
    End Sub

    Public Shared Sub RubbishClear()
        Try
            Dim GameFolder As String = Nothing
            RunInUiWait(Sub() GameFolder = McInstanceSelected?.PathIndie)
            Dim Cutoff = Date.UtcNow.AddDays(-7)
            Dim Candidates As New List(Of FileInfo)
            FindOldFiles(PathTemp, "Download", "^\d+_\d+_\d+\.tmp$", Cutoff, Candidates)
            If GameFolder IsNot Nothing Then
                FindOldFiles(GameFolder, "logs", "^\d{4}-\d{2}-\d{2}-\d+\.log\.gz$", Cutoff, Candidates)
                FindOldFiles(GameFolder, "crash-reports", "^crash-\d{4}-\d{2}-\d{2}_[\d.]+-(client|server)\.txt$", Cutoff, Candidates)
            End If
            If Candidates.Count = 0 Then
                Hint("没有可清理的过期临时文件或旧游戏日志。")
                Return
            End If
            If MyMsgBox($"发现 {Candidates.Count} 个超过 7 天的下载临时文件或当前版本的旧日志和崩溃报告。" &
                        vbCrLf & "是否清理？", "清理游戏垃圾", "清理", "取消") <> 1 Then Return
            Dim Removed = 0
            For Each Item In Candidates
                Try
                    Item.Refresh()
                    If Not Item.Exists OrElse Item.LastWriteTimeUtc >= Cutoff OrElse
                       (Item.Attributes And FileAttributes.ReparsePoint) <> 0 OrElse
                       (Item.Directory.Attributes And FileAttributes.ReparsePoint) <> 0 Then Continue For
                    Item.Delete()
                    Removed += 1
                Catch ex As IOException
                    Logger.Warn(ex, "无法清理 " & Item.FullName)
                Catch ex As UnauthorizedAccessException
                    Logger.Warn(ex, "无法清理 " & Item.FullName)
                End Try
            Next
            Hint($"已清理 {Removed} 个文件，跳过 {Candidates.Count - Removed} 个。", HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "清理游戏垃圾失败")
            Hint("清理游戏垃圾失败，请查看日志。", HintType.Red)
        End Try
    End Sub

    Private Shared Sub FindOldFiles(Root As String, FolderName As String, NamePattern As String,
                                    Cutoff As Date, Results As List(Of FileInfo))
        Dim Folder As New DirectoryInfo(Path.Combine(Root, FolderName))
        If Not Folder.Exists OrElse (Folder.Attributes And FileAttributes.ReparsePoint) <> 0 Then Return
        Results.AddRange(Folder.EnumerateFiles().Where(
            Function(Item) Item.LastWriteTimeUtc < Cutoff AndAlso (Item.Attributes And FileAttributes.ReparsePoint) = 0 AndAlso
                           Regex.IsMatch(Item.Name, NamePattern, RegexOptions.IgnoreCase)))
    End Sub

    Public Shared Sub MemoryOptimize(ShowHint As Boolean)
        Try
            MemoryOptimizeInternal(ShowHint)
        Catch ex As Exception
            Logger.Warn(ex, "内存优化失败")
            If ShowHint Then Hint("内存优化失败，请查看日志。", HintType.Red)
        End Try
    End Sub

    Public Shared Sub MemoryOptimizeInternal(ShowHint As Boolean)
        Using Current = Process.GetCurrentProcess()
            Dim Before = Current.WorkingSet64
            If Not EmptyWorkingSet(Current.Handle) Then Throw New Win32Exception(Marshal.GetLastWin32Error())
            If ShowHint Then
                Current.Refresh()
                Dim Released = Math.Max(0L, Before - Current.WorkingSet64) / 1048576
                Hint($"PCL 工作集已优化，减少约 {Released:0.0} MB。", HintType.Green)
            End If
        End Using
    End Sub

    <DllImport("psapi.dll", SetLastError:=True)>
    Private Shared Function EmptyWorkingSet(ProcessHandle As IntPtr) As Boolean
    End Function

    Public Shared Function GetRandomCave() As String
        Return CaveMessages(RandomInteger(0, CaveMessages.Length - 1))
    End Function

    Public Shared Function GetRandomHint() As String
        Return GetRandomPresetHint()
    End Function

    Public Shared Function GetRandomPresetHint() As String
        Return LaunchHints(RandomInteger(0, LaunchHints.Length - 1))
    End Function

End Class
