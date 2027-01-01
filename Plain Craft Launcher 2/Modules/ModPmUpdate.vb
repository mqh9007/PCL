Imports System.Globalization
Imports System.Text.RegularExpressions

Friend Module ModPmUpdate

    '修订号只属于指定的上游版本。上游版本变化后从 1 开始。
    Private Const RevisionUpstreamVersion As String = "2.99.2.0"
    Private Const PmRevision As Integer = 13
    Private Const Repository As String = "mqh9007/PCL"
    Friend Const ReleaseAsset As String = "Plain Craft Launcher 2.exe"
    'GitHub 将上传资产名称中的空格规范化为点。
    Private Const GitHubReleaseAsset As String = "Plain.Craft.Launcher.2.exe"
    Friend Const MaxPackageBytes As Long = 128L * 1024 * 1024
    Private ReadOnly TagPattern As New Regex("\A([0-9]+\.[0-9]+\.[0-9]+\.[0-9]+)-pm-([1-9][0-9]*)\z")
    Friend ReadOnly DigestPattern As New Regex("\A[0-9a-f]{64}\z", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
    Private ReadOnly CurrentRevision As Integer = If(VersionBaseName = RevisionUpstreamVersion, PmRevision, 1)
    Public ReadOnly PmVersionName As String = VersionBaseName & "-pm-" & CurrentRevision.ToString(CultureInfo.InvariantCulture)
    Private CheckRunning As Integer
    Private LatestReleaseTag As String

    Friend Class PmRelease
        Public Tag As String
        Public Notes As String
        Public AssetName As String
        Public Size As Long
        Public Digest As String
        Public ReadOnly Property DownloadUrl As String
            Get
                Return $"https://github.com/{Repository}/releases/download/{Tag}/{Uri.EscapeDataString(AssetName)}"
            End Get
        End Property
    End Class

    Friend Sub CheckPmUpdate(Manual As Boolean)
        If Interlocked.CompareExchange(CheckRunning, 1, 0) <> 0 Then
            If Manual Then Hint("正在检查或准备 PCL 更新")
            Return
        End If
        If Manual Then Hint("正在检查 PCL 更新")
        RunInNewThread(
        Sub()
            Try
                Dim Latest = FindLatestPmRelease()
                Volatile.Write(LatestReleaseTag, If(Latest?.Tag, ""))
                If Latest Is Nothing Then
                    If Manual Then Hint("PM 仓库尚无可用的正式发行版")
                    Return
                End If
                If Not IsNewerPmTag(Latest.Tag) Then
                    If Manual Then Hint("当前 PCL 已是最新版本")
                    Return
                End If
                If MyMsgBox($"发现新版本 {Latest.Tag}，当前版本为 {PmVersionName}。{vbCrLf}更新完成后，PCL 将自动重启。{vbCrLf}{vbCrLf}{FormatPmNotes(Latest.Notes)}",
                            "PCL 更新", "立即更新", "暂不更新",
                            BuildBody:=Function(Dialog) PmNotesView.Create($"当前版本 {PmVersionName}，更新后将自动重启。", Latest.Tag, Latest.Notes)) = 1 Then
                    DownloadAndRestartPm(Latest)
                End If
            Catch ex As Exception
                Logger.Warn(ex, "检查 PM 更新失败")
                If Manual Then Hint("检查 PCL 更新失败，请稍后重试", HintType.Red)
            Finally
                Interlocked.Exchange(CheckRunning, 0)
            End Try
        End Sub, "PM Update Check", ThreadPriority.BelowNormal)
    End Sub

    Friend Function IsPmLauncherNewest() As Boolean?
        Dim Tag = Volatile.Read(LatestReleaseTag)
        If String.IsNullOrEmpty(Tag) Then Return Nothing
        Return Not IsNewerPmTag(Tag)
    End Function

    Friend Function IsNewerPmTag(Tag As String) As Boolean
        Dim TargetVersion As Version = Nothing
        Dim Revision As Integer
        If Not TryParsePmTag(Tag, TargetVersion, Revision) Then Return False
        Dim Comparison = TargetVersion.CompareTo(Version.Parse(VersionBaseName))
        Return Comparison > 0 OrElse (Comparison = 0 AndAlso Revision > CurrentRevision)
    End Function

    Friend Function FormatPmNotes(Notes As String) As String
        Return "更新日志" & vbCrLf & If(String.IsNullOrWhiteSpace(Notes), "此版本未提供更新日志。", Notes.Trim())
    End Function

    Private Function FindLatestPmRelease() As PmRelease
        Dim Best As PmRelease = Nothing
        Dim BestVersion As Version = Nothing
        Dim BestRevision As Integer
        Const PageSize As Integer = 100
        Dim Page As Integer = 1
        Do
            Dim Json = NetRequestByClientRetry($"https://api.github.com/repos/{Repository}/releases?per_page={PageSize}&page={Page}",
                                              Accept:="application/vnd.github+json", RequireJson:=True, MaxBytes:=8 * 1024 * 1024)
            Dim Releases = JArray.Parse(Json)
            For Each Release In Releases
                If Release.Value(Of Boolean)("draft") OrElse Release.Value(Of Boolean)("prerelease") Then Continue For
                Dim Tag = Release.Value(Of String)("tag_name")
                Dim ReleaseVersion As Version = Nothing
                Dim Revision As Integer
                If Not TryParsePmTag(Tag, ReleaseVersion, Revision) Then Continue For
                If BestVersion IsNot Nothing AndAlso (ReleaseVersion < BestVersion OrElse
                   (ReleaseVersion.Equals(BestVersion) AndAlso Revision <= BestRevision)) Then Continue For
                Dim Assets = TryCast(Release("assets"), JArray)
                Dim Asset = Assets?.FirstOrDefault(
                    Function(Item)
                        Dim Name = Item.Value(Of String)("name")
                        Return (String.Equals(Name, ReleaseAsset, StringComparison.Ordinal) OrElse
                                String.Equals(Name, GitHubReleaseAsset, StringComparison.Ordinal)) AndAlso
                               String.Equals(Item.Value(Of String)("state"), "uploaded", StringComparison.Ordinal)
                    End Function)
                If Asset Is Nothing Then Continue For
                Dim Digest = Asset.Value(Of String)("digest")
                Dim Size = Asset.Value(Of Long)("size")
                If Digest Is Nothing OrElse Not Digest.StartsWith("sha256:", StringComparison.Ordinal) OrElse
                   Not DigestPattern.IsMatch(Digest.Substring(7)) OrElse Size <= 0 OrElse Size > MaxPackageBytes Then Continue For
                Best = New PmRelease With {.Tag = Tag, .Notes = Release.Value(Of String)("body"),
                                          .AssetName = Asset.Value(Of String)("name"), .Digest = Digest.Substring(7), .Size = Size}
                BestVersion = ReleaseVersion
                BestRevision = Revision
            Next
            If Releases.Count < PageSize Then Return Best
            Page += 1
        Loop
    End Function

    Private Function TryParsePmTag(Tag As String, ByRef UpstreamVersion As Version, ByRef Revision As Integer) As Boolean
        If String.IsNullOrEmpty(Tag) Then Return False
        Dim Parts = TagPattern.Match(Tag)
        Return Parts.Success AndAlso Version.TryParse(Parts.Groups(1).Value, UpstreamVersion) AndAlso
               Integer.TryParse(Parts.Groups(2).Value, NumberStyles.None, CultureInfo.InvariantCulture, Revision)
    End Function

End Module
