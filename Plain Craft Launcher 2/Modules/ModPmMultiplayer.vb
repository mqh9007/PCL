Friend Module ModPmMultiplayer

    'GitHub Actions 将仓库变量编码后注入此处。
    Private Const BundledServerList As String = ""

    Friend Function GetDefaultPmServers() As String
        Dim Configured = Environment.GetEnvironmentVariable("PCL_DEFAULT_SERVERS")
        If Configured IsNot Nothing Then Return Configured
        Return Encoding.UTF8.GetString(Convert.FromBase64String(BundledServerList))
    End Function

    Friend Sub McLaunchAddPmServers(Loader As LoaderTask(Of Integer, Integer))
        If Loader.IsCanceled Then Return
        Dim Folder = McInstanceSelected.PathIndie
        Try
            If McWatcherList.Any(Function(Watcher) Watcher.GameProcess IsNot Nothing AndAlso Not Watcher.GameProcess.HasExited AndAlso
                                                   PathUtils.IsSame(Watcher.Instance.PathIndie, Folder)) Then
                Logger.Info("同一游戏目录已有运行中的实例，跳过服务器列表写入。")
                Return
            End If
            Dim Count = McServerList.AddMissing(Folder, Settings.Get(Of String)("LaunchPmMultiplayerServers"))
            If Count > 0 Then Logger.Info($"已向 Minecraft 多人游戏列表添加 {Count} 个服务器。")
        Catch ex As Exception
            Logger.Warn(ex, "写入 Minecraft 多人游戏服务器列表失败")
            Hint("无法更新多人游戏服务器列表，游戏将继续启动。", HintType.Red)
        End Try
    End Sub

End Module

Public Class ValidatePmServerList
    Inherits Validate

    Public Overrides Function Validate(Str As String) As String
        Return McServerList.Validate(If(Str, ""))
    End Function
End Class
