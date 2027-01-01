Imports System.Windows.Controls.Primitives
Imports System.Text.RegularExpressions

Friend Module PmLinkMods
    Private Const BundledList As String = ""
    Friend ReadOnly DefaultList As String = Encoding.UTF8.GetString(Convert.FromBase64String(BundledList)).ReplaceLineEndings(",")
    Private Active As Boolean

    Friend Function BeforeLaunch(Instance As McInstance, Options As McLaunchOptions) As Boolean
        If Active Then Return False
        Show(Instance, False, Options)
        Return True
    End Function

    Friend Sub Show(Instance As McInstance, Manual As Boolean, Optional Options As McLaunchOptions = Nothing)
        If Active OrElse Instance Is Nothing OrElse IsProgramEnding Then Return
        Try
            Dim Names = Presets()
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
            Dim View As New LinkModDialog(Instance, Names)
            Dim Answer = MyMsgBox($"是否为 {Instance.Name} 补全缺少的联机模组？", "联机模组补全", "下载所选", If(Manual, "关闭", "跳过并启动"),
                     BuildBody:=AddressOf View.Build)
            If Answer <> 1 Then Return
            Dim Selected = View.Selection()
            If Selected.Count = 0 Then Return
            If McInstanceLock.IsLocked(Instance) OrElse McLaunchLoader.State = LoadState.Loading OrElse
                McWatcherList.Any(Function(w) w.GameProcess IsNot Nothing AndAlso Not w.GameProcess.HasExited AndAlso
                                           PathUtils.IsSame(w.Instance.PathIndie, Instance.PathIndie)) Then
                Hint("请先关闭正在运行的游戏并等待版本修改完成。", HintType.Red)
                Return
            End If
            If Manual Then
                QueueInstall(Instance, InstallTask(Instance, Selected))
            Else
                Options.LinkMods = Selected
            End If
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
        Private ReadOnly Folder As String
        Private ReadOnly Version As McVersion
        Private ReadOnly Rows As List(Of ModRow)
        Private ReadOnly Summary As New TextBlock With {.FontSize = 16, .TextWrapping = TextWrapping.Wrap, .Margin = New Thickness(0, 4, 0, 10)}
        Private Dialog As MyMsgText
        Private Closed As Boolean

        Public Sub New(Target As McInstance, Names As List(Of String))
            Instance = Target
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
            Dim Sizes As New HashSet(Of Long)(Files.Select(Function(f) CLng(f.Size)))
            Dim Existing = Local.FirstOrDefault(Function(m)
                Return (m.Project IsNot Nothing AndAlso m.Project.IsLike(Project)) OrElse
                    ((Sizes.Contains(m.File.Length) OrElse Sizes.Contains(-1)) AndAlso
                     (Hashes.Contains(m.ModrinthHash) OrElse (HasMd5 AndAlso Hashes.Contains(
                         CryptographyUtils.ComputeFileHash(m.File.FullName, CryptographyUtils.HashMethod.Md5)))))
            End Function)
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

        Public Function Selection() As List(Of ResourceVersion)
            Return Rows.Where(Function(r) r.Candidate IsNot Nothing AndAlso r.Choice.IsChecked.GetValueOrDefault()).
                Select(Function(r) r.Candidate).ToList()
        End Function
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

    Private Function Presets() As List(Of String)
        Return Settings.Get(Of String)("PmLinkModList").Split({","c, "，"c}, StringSplitOptions.RemoveEmptyEntries).
                Select(Function(s) s.Trim()).Where(Function(s) s <> "").Distinct(StringComparer.OrdinalIgnoreCase).ToList()
    End Function

    Private WarmupEnabled As Boolean
    Private ReadOnly Searches As New System.Collections.Concurrent.ConcurrentDictionary(Of String, Lazy(Of ResourceProject))

    Friend Sub EnableWarmup()
        Volatile.Write(WarmupEnabled, True)
        Warmup(McInstanceSelected)
    End Sub

    Friend Sub Warmup(Instance As McInstance)
        If Not Volatile.Read(WarmupEnabled) OrElse Instance Is Nothing Then Return
        RunInNewThread(
        Sub()
            Try
                If Not Instance.Modable Then Return
                For Each Preset In Presets()
                    If IsProgramEnding OrElse McInstanceSelected IsNot Instance Then Return
                    Try
                        FindProject(Preset, Instance.Version)
                    Catch ex As Exception
                        Logger.Warn(ex, "预加载联机模组失败：" & Preset)
                    End Try
                Next
            Catch ex As Exception
                Logger.Warn(ex, "预加载联机模组失败")
            End Try
        End Sub, "PM Link Mod Warmup")
    End Sub

    Private Function FindProject(Name As String, Version As McVersion) As ResourceProject
        Dim Key = $"{NameKey(Name)}:{Version.VanillaName}:{Version.ModLoaders}"
        Dim Search = Searches.GetOrAdd(Key, Function(k) New Lazy(Of ResourceProject)(Function() ResolveProject(Name, Version)))
        Try
            Dim Result = Search.Value
            If Result IsNot Nothing Then Return Result
        Catch
            Searches.TryRemove(Key, Search)
            Throw
        End Try
        Searches.TryRemove(Key, Search)
        Return Nothing
    End Function

    Private Function ResolveProject(Name As String, Version As McVersion) As ResourceProject
        Dim Fallback As ResourceProject = Nothing
        Dim Failure As Exception = Nothing
        For Each Source In {ResourcePlatforms.CurseForge, ResourcePlatforms.Modrinth}
            Try
                Dim Project = SearchProject(Name, Version, Source)
                If Project Is Nothing Then Continue For
                Dim Files = ResourceVersion.FromProjectId(Project.Id, Source, False)
                If Files.Any(Function(f) IsCompatible(f, Version)) Then Return Project
                Fallback = If(Fallback, Project)
            Catch ex As Exception
                Failure = ex
                Logger.Warn(ex, $"查询 {Source} 联机模组失败：{Name}")
            End Try
        Next
        If Fallback Is Nothing AndAlso Failure IsNot Nothing Then Throw Failure
        Return Fallback
    End Function

    Private Function SearchProject(Name As String, Version As McVersion, Source As ResourcePlatforms) As ResourceProject
        Dim Request As New ResourceSearcher.SearchRequest(ResourceTypes.Mod, New ResourceSearcher.SearchResult, 1) With {
            .SearchText = Name, .Sources = Source, .ModLoaders = Version.ModLoaders}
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
        Return Item.DownloadAvailable AndAlso If(Item.FileGameVersions, Item.GameVersions).Contains(Version.VanillaName, StringComparer.OrdinalIgnoreCase) AndAlso
            (Item.ModLoaders And Version.ModLoaders) <> ModLoaders.None AndAlso
            Item.DownloadUrls.Any() AndAlso Regex.IsMatch(If(Item.Hash, ""), "\A(?:[0-9a-f]{32}|[0-9a-f]{40})\z", RegexOptions.IgnoreCase) AndAlso
            Item.Size > 0 AndAlso
            Item.FileName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 AndAlso
            Regex.IsMatch(Item.FileName, "\.(jar|litemod)$", RegexOptions.IgnoreCase)
    End Function

    Private ReadOnly InstallGate As New SemaphoreSlim(1, 1)

    Friend Sub QueueInstall(Instance As McInstance, StepLoader As LoaderBase)
        Dim Combo As New LoaderCombo(Of Integer)(StepLoader.Name & "：" & Instance.Name, {StepLoader})
        Combo.OnStateChanged =
            Sub()
                LoaderStateChangedHintOnly(Combo)
                If Combo.State <> LoadState.Finished Then Return
                RunInUi(Sub()
                            If FrmInstanceMod IsNot Nothing AndAlso FrmInstanceMod.IsLoaded AndAlso
                                PageInstanceLeft.Instance Is Instance Then FrmInstanceMod.ReloadModList(True)
                        End Sub)
            End Sub
        Combo.Start(1)
        LoaderTaskbarAdd(Combo)
        FrmMain.BtnExtraDownload.ShowRefresh()
        FrmMain.BtnExtraDownload.Ribble()
    End Sub

    Friend Function InstallTask(Instance As McInstance, Roots As List(Of ResourceVersion),
                                Optional Imported As IEnumerable(Of String) = Nothing) As LoaderBase
        Dim Folder = Path.Combine(Instance.PathIndie, "mods")
        Return New LoaderTask(Of Integer, Integer)(If(Imported Is Nothing, "补全联机模组及前置", "补全前置模组"),
            Sub(Worker)
                Dim Items = If(Imported Is Nothing, Roots, Identify(Imported))
                If Items.Count > 0 Then Install(Worker, Folder, Instance.Version, Items, Nothing)
            End Sub) With {.ProgressWeight = 12}
    End Function

    Friend Function ManualTask(Item As ResourceVersion, Target As String, Game As String, Loaders As ModLoaders) As LoaderBase
        Return New LoaderTask(Of Integer, Integer)("下载模组及前置",
            Sub(Worker)
                Dim Folder = Path.GetDirectoryName(Target)
                Dim Candidates = New List(Of McInstance) From {McInstanceSelected}
                Candidates.AddRange(McInstanceList.Values.SelectMany(Function(group) group))
                Dim Match = Candidates.FirstOrDefault(Function(v) v IsNot Nothing AndAlso v.IsLoaded AndAlso
                    PathUtils.IsSame(Path.Combine(v.PathIndie, "mods"), Folder) AndAlso IsCompatible(Item, v.Version))
                Dim Version As McVersion
                If Match IsNot Nothing Then
                    Version = Match.Version
                Else
                    If Not Item.GameVersions.Contains(Game) Then Game = Item.GameVersions.First()
                    Version = New McVersion(Game, True)
                    If (Loaders And Item.ModLoaders) = ModLoaders.None Then Loaders = Item.ModLoaders
                    If Loaders <> ModLoaders.None Then Version.ModLoaderVersions.Add(Loaders.Flags.First(), "")
                End If
                Install(Worker, Folder, Version, New List(Of ResourceVersion) From {Item}, Target)
            End Sub) With {.ProgressWeight = 6}
    End Function

    '复用本地资源识别的指纹接口；指纹命中后再校验文件哈希。
    Private Function Identify(Imported As IEnumerable(Of String)) As List(Of ResourceVersion)
        Dim Pending = Imported.Where(Function(f) File.Exists(f)).Select(Function(f) New LocalResourceFile(f)).ToList()
        Dim Result As New List(Of ResourceVersion)
        If Pending.Count = 0 Then Return Result
        Try
            Dim Hashes = Pending.Select(Function(m) m.CurseForgeHash).Distinct().ToList()
            Dim Matches As JContainer = DlModRequest("https://api.curseforge.com/v1/fingerprints/432", HttpMethod.Post,
                $"{{""fingerprints"": [{Hashes.Join(",")}]}}", "application/json")("data")("exactMatches")
            For Each Entry In Matches
                Dim Item = ResourceVersion.FromPlatformJson(Entry("file"), ResourceTypes.Mod)
                If Pending.RemoveAll(Function(m) MatchesHash(m, Item.Hash)) > 0 Then Result.Add(Item)
            Next
        Catch ex As Exception
            Logger.Warn(ex, "CurseForge 本地模组识别失败")
        End Try
        If Pending.Count > 0 Then
            Dim Hashes = Pending.Select(Function(m) m.ModrinthHash).Distinct().ToList()
            Dim Data As JObject = DlModRequest("https://api.modrinth.com/v2/version_files", HttpMethod.Post,
                $"{{""hashes"": [""{Hashes.Join(""",""")}""], ""algorithm"": ""sha1""}}", "application/json")
            For Each Hash In Hashes
                If Data(Hash) Is Nothing Then
                    Hint("有本地模组未能识别，请手动检查前置。", HintType.Red)
                    Continue For
                End If
                Dim Item = ResourceVersion.FromPlatformJson(Data(Hash), ResourceTypes.Mod)
                If Item.Hash = Hash Then Result.Add(Item)
            Next
        End If
        Return Result
    End Function

    Private Function MatchesHash(Entry As LocalResourceFile, Hash As String) As Boolean
        If String.IsNullOrEmpty(Hash) Then Return False
        Return If(Hash.Length = 32, CryptographyUtils.ComputeFileHash(Entry.File.FullName, CryptographyUtils.HashMethod.Md5),
                  Entry.ModrinthHash).Equals(Hash, StringComparison.OrdinalIgnoreCase)
    End Function

    Private Sub Install(Worker As LoaderBase, Folder As String, Version As McVersion, Roots As List(Of ResourceVersion), CustomTarget As String)
        Dim Token = Worker.CreateCancellationToken()
        InstallGate.Wait(Token)
        Try
            Dim Plan As New InstallPlan(Folder, Version, Token)
            For Each Item In Roots
                If CustomTarget IsNot Nothing Then Plan.CheckOtherVersions(Item)
                Plan.Visit(Item, CustomTarget)
            Next
            Dim Count = Plan.Files.Count
            For i = 0 To Count - 1
                Token.ThrowIfCancellationRequested()
                Dim Entry = Plan.Files(i)
                Dim Progress = Worker.CreateSyncProgressProvider(i / Count, (i + 1) / Count)
                InstallFile(Entry.Value, Entry.Key, Version, Token, Progress, Roots.Contains(Entry.Value))
            Next
        Finally
            InstallGate.Release()
        End Try
    End Sub

    Private Class InstallPlan
        Private ReadOnly Folder As String
        Private ReadOnly Version As McVersion
        Private ReadOnly Token As CancellationToken
        Private ReadOnly Local As List(Of LocalResourceFile)
        Private ReadOnly Seen As New Dictionary(Of String, ResourceVersion)
        Private ReadOnly Hashes As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly Targets As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Public ReadOnly Files As New List(Of KeyValuePair(Of String, ResourceVersion))

        Public Sub New(Location As String, Game As McVersion, Cancellation As CancellationToken)
            Folder = Location
            Version = Game
            Token = Cancellation
            Local = ReadMods(Location, Game)
        End Sub

        Public Sub CheckOtherVersions(Item As ResourceVersion)
            If Local.Count = 0 Then Return
            Dim Versions = ResourceVersion.FromProjectId(Item.SourceProjectId, Item.SourcePlatform, False)
            Dim Other = Versions.Where(Function(v) v.Hash <> Item.Hash).ToLookup(Function(v) CLng(v.Size))
            For Each Entry In Local
                If Other(Entry.File.Length).Any(Function(v) MatchesHash(Entry, v.Hash)) Then
                    Throw New IOException("已安装其他版本，请在 Mod 管理中更新或移除：" & Entry.File.Name)
                End If
            Next
        End Sub

        '进入节点时登记，返回时下载。循环依赖与多个根共用的前置只处理一次。
        Public Sub Visit(Item As ResourceVersion, Optional CustomTarget As String = Nothing)
            Token.ThrowIfCancellationRequested()
            Dim Key = Item.SourcePlatform.ToString() & ":" & Item.SourceProjectId
            If Seen.ContainsKey(Key) Then Return
            Seen.Add(Key, Item)
            If Not Hashes.Add(Item.Hash) Then Return
            For Each Requirement In Item.Required
                Token.ThrowIfCancellationRequested()
                Dim DepKey = Item.SourcePlatform.ToString() & ":" & Requirement.Key
                Dim Pick As ResourceVersion = Nothing
                If Not Seen.TryGetValue(DepKey, Pick) Then
                    Dim Versions = ResourceVersion.FromProjectId(Requirement.Key, Item.SourcePlatform, False)
                    Dim ByHash = Versions.Where(Function(v) Not String.IsNullOrEmpty(v.Hash)).
                        GroupBy(Function(v) v.Hash).ToDictionary(Function(g) g.Key, Function(g) g.First(), StringComparer.OrdinalIgnoreCase)
                    Dim HasMd5 = ByHash.Keys.Any(Function(h) h.Length = 32)
                    Dim Sizes As New HashSet(Of Long)(Versions.Select(Function(v) CLng(v.Size)))
                    For Each Entry In Local
                        If Not Sizes.Contains(Entry.File.Length) AndAlso Not Sizes.Contains(-1) Then Continue For
                        If ByHash.TryGetValue(Entry.ModrinthHash, Pick) OrElse
                            (HasMd5 AndAlso ByHash.TryGetValue(CryptographyUtils.ComputeFileHash(Entry.File.FullName, CryptographyUtils.HashMethod.Md5), Pick)) Then
                            If Not Entry.IsEnabled Then Throw New IOException("请先启用前置模组：" & Entry.File.Name)
                            Exit For
                        End If
                    Next
                    If Pick Is Nothing Then
                        Dim Project = ResourceProject.FromProjectId(Requirement.Key, Item.SourcePlatform)
                        Dim Existing = Local.FirstOrDefault(Function(m) m.Project IsNot Nothing AndAlso m.Project.IsLike(Project))
                        If Existing IsNot Nothing Then
                            If Not Existing.IsEnabled OrElse Not String.IsNullOrEmpty(Requirement.Value) Then
                                Throw New IOException("请检查已安装的前置模组：" & Existing.File.Name)
                            End If
                            Continue For
                        End If
                        Pick = Versions.Where(Function(v) IsCompatible(v, Version) AndAlso
                            (String.IsNullOrEmpty(Requirement.Value) OrElse v.Id = Requirement.Value)).
                            OrderBy(Function(v) v.ReleaseType).ThenByDescending(Function(v) v.ReleaseDate).FirstOrDefault()
                    End If
                End If
                If Pick Is Nothing OrElse (Not String.IsNullOrEmpty(Requirement.Value) AndAlso Pick.Id <> Requirement.Value) Then
                    Throw New IOException($"{Item.FileName} 缺少兼容的前置模组：{Requirement.Key}")
                End If
                Visit(Pick)
            Next
            If Local.Any(Function(m) (Item.Size <= 0 OrElse m.File.Length = Item.Size) AndAlso MatchesHash(m, Item.Hash)) Then Return
            Dim Target = If(CustomTarget, Path.Combine(Folder, Item.FileName))
            If Not Targets.Add(Target) OrElse File.Exists(Target) OrElse File.Exists(Target & ".disabled") OrElse File.Exists(Target & ".old") Then
                Throw New IOException("模组文件已存在或存在同名冲突：" & Target)
            End If
            Files.Add(New KeyValuePair(Of String, ResourceVersion)(Target, Item))
        End Sub
    End Class

    Private Sub InstallFile(Item As ResourceVersion, Target As String, Version As McVersion, Token As CancellationToken,
                            Progress As ProgressProvider, IsRoot As Boolean)
        Dim Folder = Path.GetDirectoryName(Target)
        Directory.CreateDirectory(Folder)
        Dim Temp = Path.Combine(Folder, ".pcl-" & Guid.NewGuid().ToString("N") & ".tmp")
        Try
            Dim Reason = If(IsRoot, ResourceVersion.DownloadReason.Standalone, ResourceVersion.DownloadReason.Dependency)
            Dim Download As New LoaderDownload("下载模组", {Item.ToNetFile(Temp, Reason, Version.VanillaName, Version.ModLoaders)})
            Try
                Download.WaitForExit(c:=Token, p:=Progress)
            Catch ex As OperationCanceledException
                Download.Cancel()
                Throw
            End Try
            Token.ThrowIfCancellationRequested()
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
