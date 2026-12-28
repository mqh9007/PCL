Imports System.Globalization
Imports System.Text.RegularExpressions

Friend Module ModPmUpdate

    '修订号只属于指定的上游版本。上游版本变化后从 1 开始。
    Private Const RevisionUpstreamVersion As String = "2.99.2.0"
    Private Const PmRevision As Integer = 1
    Private Const Repository As String = "mqh9007/PCL"
    Private Const ReleaseAsset As String = "PCL-PM.exe"
    Private ReadOnly TagPattern As New Regex("\A([0-9]+\.[0-9]+\.[0-9]+\.[0-9]+)-pm-([1-9][0-9]*)\z")
    Private ReadOnly CurrentRevision As Integer = If(VersionBaseName = RevisionUpstreamVersion, PmRevision, 1)
    Public ReadOnly PmVersionName As String = VersionBaseName & "-pm-" & CurrentRevision.ToString(CultureInfo.InvariantCulture)
    Private CheckRunning As Integer
    Private LatestReleaseTag As String

    Friend Sub CheckPmUpdate(Manual As Boolean)
        If Interlocked.CompareExchange(CheckRunning, 1, 0) <> 0 Then
            If Manual Then Hint("正在检查 PCL 更新")
            Return
        End If
        If Manual Then Hint("正在检查 PCL 更新")
        RunInNewThread(
        Sub()
            Try
                Dim Latest = FindLatestPmRelease()
                Volatile.Write(LatestReleaseTag, If(Latest, ""))
                If Latest Is Nothing Then
                    If Manual Then Hint("PM 仓库尚无可用的正式发行版")
                    Return
                End If
                If IsPmLauncherNewest().GetValueOrDefault() Then
                    If Manual Then Hint("当前 PCL 已是最新版本")
                    Return
                End If
                If MyMsgBox($"发现新版本 {Latest}，当前版本为 {PmVersionName}。{vbCrLf}前往 GitHub 发行页可下载新版。", "PCL 更新", "打开发行页", "稍后") = 1 Then
                    RunInUi(Sub() OpenWebsite($"https://github.com/{Repository}/releases/tag/{Latest}"))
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
        Dim LatestVersion As Version = Nothing
        Dim LatestRevision As Integer
        If Not TryParsePmTag(Tag, LatestVersion, LatestRevision) Then Return Nothing
        Dim Comparison = LatestVersion.CompareTo(Version.Parse(VersionBaseName))
        Return Comparison < 0 OrElse (Comparison = 0 AndAlso LatestRevision <= CurrentRevision)
    End Function

    Private Function FindLatestPmRelease() As String
        Dim BestTag As String = Nothing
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
                Dim Tag = CStr(Release("tag_name"))
                Dim ReleaseVersion As Version = Nothing
                Dim Revision As Integer
                If Not TryParsePmTag(Tag, ReleaseVersion, Revision) Then Continue For
                Dim Assets = TryCast(Release("assets"), JArray)
                If Assets Is Nothing OrElse Not Assets.Any(Function(Asset) String.Equals(CStr(Asset("name")), ReleaseAsset, StringComparison.Ordinal) AndAlso
                                                                String.Equals(CStr(Asset("state")), "uploaded", StringComparison.Ordinal)) Then Continue For
                If BestVersion Is Nothing OrElse ReleaseVersion > BestVersion OrElse
                   (ReleaseVersion.Equals(BestVersion) AndAlso Revision > BestRevision) Then
                    BestTag = Tag
                    BestVersion = ReleaseVersion
                    BestRevision = Revision
                End If
            Next
            If Releases.Count < PageSize Then Return BestTag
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
