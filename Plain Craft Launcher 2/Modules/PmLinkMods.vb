Imports System.Windows.Controls.Primitives
Imports System.Text.RegularExpressions

Friend Module PmLinkMods
    Private Const BundledList As String = ""
    Friend ReadOnly DefaultList As String = Encoding.UTF8.GetString(Convert.FromBase64String(BundledList)).ReplaceLineEndings(",")
    Private Active As Boolean

    Friend Function BeforeLaunch(Instance As McInstance) As Boolean
        If Active Then Return False
        Show(Instance, False)
        Return True
    End Function

    Friend Sub Show(Instance As McInstance, Manual As Boolean)
        If Active OrElse Instance Is Nothing OrElse IsProgramEnding Then Return
        Try
            Dim Names = Settings.Get(Of String)("PmLinkModList").Split({","c, "，"c}, StringSplitOptions.RemoveEmptyEntries).
                Select(Function(s) s.Trim()).Where(Function(s) s <> "").Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            If Names.Count = 0 Then
                If Manual Then MyMsgBox("请先在「设置 → 其他 → 联机模组」中填写模组原名。", "联机模组补全")
                Return
            End If
            If Not Manual AndAlso Settings.Get(Of Boolean)("VersionPmLinkModsAsked", Instance) Then Return
            If Not Instance.Modable OrElse Instance.Version.ModLoaders = ModLoaders.None OrElse McInstanceLock.IsLocked(Instance) Then
                If Manual Then Hint("请先确认版本已安装模组加载器，且版本修改已完成。", HintType.Red)
                Return
            End If
            Active = True
            Dim View As New LinkModDialog(Instance, Names, Manual)
            MyMsgBox($"是否为 {Instance.Name} 补全缺少的联机模组？", "联机模组补全", "下载所选", If(Manual, "关闭", "跳过并启动"),
                     Button1Action:=AddressOf View.Install, BuildBody:=AddressOf View.Build)
        Catch ex As Exception
            Logger.Warn(ex, "检查联机模组失败")
            If Manual Then Hint("联机模组检查失败，请查看日志。", HintType.Red)
        Finally
            Active = False
        End Try
    End Sub

    Private Class ModRow
        Public ReadOnly Name As String
        Public ReadOnly Choice As New ToggleButton With {.IsEnabled = False, .Margin = New Thickness(0, 9, 0, 9)}
        Private ReadOnly Icon As New MyImage With {.Width = 40, .Height = 40, .Margin = New Thickness(0, 0, 13, 0)}
        Private ReadOnly Title As New TextBlock With {.FontSize = 16, .TextTrimming = TextTrimming.CharacterEllipsis}
        Private ReadOnly Description As New TextBlock With {.FontSize = 13, .Foreground = Brushes.DimGray, .TextTrimming = TextTrimming.CharacterEllipsis}
        Private ReadOnly State As New TextBlock With {.FontSize = 14, .VerticalAlignment = VerticalAlignment.Center, .Margin = New Thickness(12, 0, 0, 0)}
        Public Candidate As ResourceVersion

        Public Sub New(RawName As String)
            Name = RawName
            Title.Text = Name
            Description.Text = "正在查询社区资源…"
            Icon.Source = PathImage & "Icons/NoIcon.png"
            DockPanel.SetDock(State, Dock.Right)
            Title.SetBinding(TextBlock.ForegroundProperty, New Binding(NameOf(ToggleButton.Foreground)) With {.Source = Choice})
            Dim Panel As New DockPanel()
            Panel.Children.Add(Icon)
            Panel.Children.Add(State)
            Dim Info As New StackPanel With {.VerticalAlignment = VerticalAlignment.Center}
            Info.Children.Add(Title)
            Info.Children.Add(Description)
            Panel.Children.Add(Info)
            Choice.Content = Panel
            Status("检测中", Brushes.SteelBlue)
        End Sub

        Public Sub SetProject(Project As ResourceProject)
            Title.Text = Project.TranslatedName
            Title.ToolTip = Project.RawName
            Project.ApplyLogoToMyImage(Icon)
            Description.Text = Project.RawName & " · " & Project.Platform.ToString()
        End Sub

        Public Sub Status(Text As String, Color As Brush, Optional Detail As String = Nothing)
            State.Text = Text
            State.Foreground = Color
            If Detail IsNot Nothing Then Description.Text = Detail
            Description.ToolTip = Description.Text
        End Sub
    End Class

    Private Class LinkModDialog
        Private ReadOnly Instance As McInstance
        Private ReadOnly Manual As Boolean
        Private ReadOnly Folder As String
        Private ReadOnly Version As McVersion
        Private ReadOnly Rows As List(Of ModRow)
        Private ReadOnly Summary As New TextBlock With {.FontSize = 16, .TextWrapping = TextWrapping.Wrap, .Margin = New Thickness(0, 4, 0, 10)}
        Private Dialog As MyMsgText
        Private Closed As Boolean
        Private Installing As Boolean

        Public Sub New(Target As McInstance, Names As List(Of String), IsManual As Boolean)
            Instance = Target
            Manual = IsManual
            Folder = Path.Combine(Target.PathIndie, "mods")
            Version = Target.Version
            Rows = Names.Select(Function(s) New ModRow(s)).ToList()
            For Each Row In Rows
                AddHandler Row.Choice.Click, Sub(sender, e) RefreshSelection()
            Next
        End Sub

        Public Function Build(Window As MyMsgText) As UIElement
            Dialog = Window
            Dialog.Btn1.IsEnabled = False
            Dim Body As New StackPanel With {.MinWidth = 365, .MaxWidth = 600}
            Body.Children.Add(New TextBlock With {.Text = $"{Instance.Name}  ·  {Version.VanillaName}  ·  {Version.ModLoaders}",
                .FontSize = 17, .TextWrapping = TextWrapping.Wrap, .FontWeight = FontWeights.SemiBold})
            Summary.Text = "正在检查已安装的模组和可用版本…"
            Body.Children.Add(Summary)
            Dim RowStyle = DirectCast(Window.FindResource("LinkModSelectionRow"), Style)
            For Each Row In Rows
                Row.Choice.Style = RowStyle
                Body.Children.Add(Row.Choice)
            Next
            AddHandler Body.Unloaded, Sub() Volatile.Write(Closed, True)
            Settings.Set("VersionPmLinkModsAsked", True, Instance)
            RunInNewThread(AddressOf Scan, "PM Link Mod Scan")
            Return Body
        End Function

        Private Sub Scan()
            Try
                Dim Local = ReadMods(Folder, Version)
                Dim Targets As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                For Each Row In Rows
                    If Volatile.Read(Closed) Then Return
                    Try
                        CheckRow(Row, Local)
                        If Row.Candidate IsNot Nothing AndAlso Not Targets.Add(Row.Candidate.FileName) Then
                            Row.Candidate = Nothing
                            RunInUiWait(Sub() Row.Status("重复项", Brushes.Gray))
                        End If
                    Catch ex As Exception
                        Logger.Warn(ex, "检查联机模组失败：" & Row.Name)
                        RunInUiWait(Sub() Row.Status("查询失败", Brushes.Firebrick, "请检查网络或稍后重试"))
                    End Try
                Next
                RunInUiWait(
                Sub()
                    If Volatile.Read(Closed) Then Return
                    For Each Row In Rows.Where(Function(Item) Item.Candidate IsNot Nothing)
                        Row.Choice.IsEnabled = True
                    Next
                    RefreshSelection()
                End Sub)
            Catch ex As Exception
                Logger.Warn(ex, "读取本地联机模组失败")
                RunInUi(Sub() Summary.Text = "读取本地模组失败，请检查 Mod 文件夹后重试。")
            End Try
        End Sub

        Private Sub RefreshSelection()
            If Installing Then Return
            Dim Available = Rows.Where(Function(Row) Row.Candidate IsNot Nothing).Count()
            Dim Selected = Rows.Where(Function(Row) Row.Candidate IsNot Nothing AndAlso Row.Choice.IsChecked.GetValueOrDefault()).Count()
            Summary.Text = If(Available = 0, "检查完成，没有可直接补全的模组。",
                              $"可补全 {Available} 个模组，已选择 {Selected} 个。")
            Dialog.Btn1.IsEnabled = Selected > 0
        End Sub

        Private Sub CheckRow(Row As ModRow, Local As List(Of LocalResourceFile))
            Dim Project = FindProject(Row.Name, Version)
            If Project Is Nothing Then
                RunInUiWait(Sub() Row.Status("未匹配", Brushes.DarkOrange, "请核对模组原名和加载器"))
                Return
            End If
            RunInUiWait(Sub() Row.SetProject(Project))
            If Volatile.Read(Closed) Then Return
            Dim Files = ResourceVersion.FromProjectId(Project.Id, Project.Platform, LoadDependencies:=False)
            Dim Hashes As New HashSet(Of String)(Files.Select(Function(f) f.Hash), StringComparer.OrdinalIgnoreCase)
            Dim HasMd5 = Hashes.Any(Function(Hash) Hash IsNot Nothing AndAlso Hash.Length = 32)
            Dim Existing = Local.FirstOrDefault(Function(m) Hashes.Contains(m.ModrinthHash) OrElse
                (m.Project IsNot Nothing AndAlso m.Project.IsLike(Project)) OrElse
                (HasMd5 AndAlso Hashes.Contains(CryptographyUtils.ComputeFileHash(m.File.FullName, CryptographyUtils.HashMethod.Md5))))
            If Existing IsNot Nothing Then
                RunInUiWait(Sub() Row.Status(If(Existing.IsEnabled, "已安装", "已禁用"),
                    If(Existing.IsEnabled, Brushes.SeaGreen, Brushes.SlateGray), Existing.File.Name))
                Return
            End If
            Dim Pick = Files.Where(Function(f) IsCompatible(f, Version)).
                OrderBy(Function(f) f.ReleaseType).ThenByDescending(Function(f) f.ReleaseDate).FirstOrDefault()
            If Pick Is Nothing Then
                RunInUiWait(Sub() Row.Status("不兼容", Brushes.DarkOrange))
                Return
            End If
            If Local.Any(Function(m) String.Equals(m.EnabledName, Pick.FileName, StringComparison.OrdinalIgnoreCase)) Then
                RunInUiWait(Sub() Row.Status("文件冲突", Brushes.Firebrick, Pick.FileName))
                Return
            End If
            Row.Candidate = Pick
            RunInUiWait(Sub() Row.Status("待补全", Brushes.RoyalBlue, Project.RawName & " · " & Pick.FileName))
        End Sub

        Public Sub Install()
            If Not Dialog.Btn1.IsEnabled Then Return
            If McInstanceLock.IsLocked(Instance) OrElse McLaunchLoader.State = LoadState.Loading OrElse
               McWatcherList.Any(Function(w) w.GameProcess IsNot Nothing AndAlso Not w.GameProcess.HasExited AndAlso
                                             PathUtils.IsSame(w.Instance.PathIndie, Instance.PathIndie)) Then
                Hint("请先关闭正在运行的游戏并等待版本修改完成。", HintType.Red)
                Return
            End If
            Dim Selected = Rows.Where(Function(Row) Row.Candidate IsNot Nothing AndAlso Row.Choice.IsChecked.GetValueOrDefault()).ToList()
            If Selected.Count = 0 Then Return
            Installing = True
            For Each Row In Rows
                Row.Choice.IsEnabled = False
            Next
            Dialog.Btn1.IsEnabled = False
            Dialog.Btn2.IsEnabled = False
            Summary.Text = "正在下载并校验模组…"
            RunInNewThread(
            Sub()
                Dim Completed = 0
                Dim Failed = 0
                For Each Row In Selected
                    Try
                        RunInUiWait(Sub() Row.Status("下载中", Brushes.DarkCyan))
                        InstallFile(Row.Candidate, Folder, Version)
                        Completed += 1
                        RunInUiWait(Sub() Row.Status("已补全", Brushes.SeaGreen))
                    Catch ex As Exception
                        Failed += 1
                        Logger.Warn(ex, "补全联机模组失败：" & Row.Name)
                        RunInUiWait(Sub() Row.Status("安装失败", Brushes.Firebrick, ex.Message))
                    End Try
                Next
                RunInUi(
                Sub()
                    Summary.Text = $"已补全 {Completed} 个模组" & If(Failed > 0, $"，{Failed} 个失败。", "。")
                    Dialog.Btn1.Visibility = Visibility.Collapsed
                    Dialog.Btn2.Text = If(Manual, "完成", "继续启动")
                    Dialog.Btn2.IsEnabled = True
                    If Completed > 0 AndAlso FrmInstanceMod IsNot Nothing AndAlso FrmInstanceMod.IsLoaded AndAlso
                        PageInstanceLeft.Instance Is Instance Then FrmInstanceMod.ReloadModList(True)
                End Sub)
            End Sub, "PM Link Mod Install")
        End Sub
    End Class

    Private Function ReadMods(Folder As String, Version As McVersion) As List(Of LocalResourceFile)
        Dim Result As New List(Of LocalResourceFile)
        Dim Folders As New List(Of String) From {Folder}
        If Version.ModLoaders.HasFlagF(ModLoaders.Forge) AndAlso Version.Vanilla.Major < 13 Then
            Folders.Add(Path.Combine(Folder, Version.VanillaName))
        End If
        For Each Location In Folders.Where(Function(d) Directory.Exists(d))
            For Each FullName In Directory.EnumerateFiles(Location)
                Dim Entry As New LocalResourceFile(FullName)
                If Not Regex.IsMatch(FullName, "\.(jar|zip|litemod)(\.disabled|\.old)?$", RegexOptions.IgnoreCase) Then Continue For
                If LocalResourceLoader.Output IsNot Nothing Then
                    Entry = If(LocalResourceLoader.Output.FirstOrDefault(Function(m) PathUtils.IsSame(m.File.FullName, FullName)), Entry)
                End If
                Result.Add(Entry)
            Next
        Next
        Return Result.OrderByDescending(Function(m) m.IsEnabled).ToList()
    End Function

    Private Function FindProject(Name As String, Version As McVersion) As ResourceProject
        Dim Request As New ResourceSearcher.SearchRequest(ResourceTypes.Mod, New ResourceSearcher.SearchResult, 1) With {
            .SearchText = Name, .ModLoaders = Version.ModLoaders}
        Try
            ResourceSearcher.GetLoader(Function() Request).WaitForExit(Request)
        Catch ex As Exception When ex.Message.Contains("没有搜索结果")
            Return Nothing
        End Try
        Dim Key = NameKey(Name)
        Return Request.Storage.Results.FirstOrDefault(Function(p) NameKey(p.RawName) = Key OrElse NameKey(p.Slug) = Key)
    End Function

    Private Function NameKey(Name As String) As String
        Dim Plain = Regex.Replace(If(Name, ""), "(?i)\s*[\[(](?:(?:neo)?forge|fabric|quilt|[ ,/+&-])+[\])]\s*$", "")
        Return Regex.Replace(Plain.ToLowerInvariant(), "[\s_-]+", "")
    End Function

    Private Function IsCompatible(Item As ResourceVersion, Version As McVersion) As Boolean
        Return Item.DownloadAvailable AndAlso Item.GameVersions.Contains(Version.VanillaName, StringComparer.OrdinalIgnoreCase) AndAlso
            (Item.ModLoaders And Version.ModLoaders) <> ModLoaders.None AndAlso
            Item.DownloadUrls.Any() AndAlso Regex.IsMatch(If(Item.Hash, ""), "\A(?:[0-9a-f]{32}|[0-9a-f]{40})\z", RegexOptions.IgnoreCase) AndAlso
            Item.Size > 0 AndAlso
            Item.FileName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 AndAlso
            Regex.IsMatch(Item.FileName, "\.(jar|litemod)$", RegexOptions.IgnoreCase)
    End Function

    Private Sub InstallFile(Item As ResourceVersion, Folder As String, Version As McVersion)
        Dim Target = Path.Combine(Folder, Item.FileName)
        Directory.CreateDirectory(Folder)
        Dim Temp = Path.Combine(Folder, ".pcl-" & Guid.NewGuid().ToString("N") & ".tmp")
        Try
            Dim Download As New LoaderDownload("下载联机模组", {
                Item.ToNetFile(Temp, ResourceVersion.DownloadReason.Standalone, Version.VanillaName, Version.ModLoaders)})
            Download.WaitForExit()
            Dim Check As New FileChecker With {.ActualSize = Item.Size, .Hash = Item.Hash}
            Dim Problem = Check.Check(Temp)
            If Problem IsNot Nothing Then Throw New InvalidDataException(Problem)
            Using Archive = FileUtils.OpenZip(Temp)
                If Archive.Entries.Count = 0 Then Throw New InvalidDataException("下载的模组文件为空。")
            End Using
            If File.Exists(Target & ".disabled") OrElse File.Exists(Target & ".old") Then Throw New IOException("已存在禁用的同名文件。")
            File.Move(Temp, Target)
        Finally
            FileUtils.Delete(Temp)
        End Try
    End Sub
End Module
