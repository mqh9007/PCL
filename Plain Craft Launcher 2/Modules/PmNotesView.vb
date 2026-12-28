Imports System.Text.RegularExpressions

Friend Module PmNotesView
    '只构造 WPF 文本元素，发行说明中的 HTML 和 XAML 均作为纯文本处理。
    Private ReadOnly InlinePattern As New Regex("(`[^`]+`|\*\*[^*]+\*\*|__[^_]+__|\*[^*]+\*|\[[^\]]+\]\(https://[^)\s]+\))", RegexOptions.IgnoreCase)

    Friend Function Create(Message As String, Tag As String, Notes As String) As UIElement
        Dim Body As New StackPanel With {.MaxWidth = 680, .MinWidth = 350}
        Dim VersionLabel As New TextBlock With {.Text = Tag, .FontSize = 21, .FontWeight = FontWeights.SemiBold}
        VersionLabel.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush3")
        Body.Children.Add(VersionLabel)
        Body.Children.Add(New TextBlock With {.Text = Message, .FontSize = 16, .Margin = New Thickness(0, 4, 0, 10), .TextWrapping = TextWrapping.Wrap})
        If String.IsNullOrWhiteSpace(Notes) Then Notes = "此版本未提供更新日志。"
        Dim InCode As Boolean = False
        For Each Line In Regex.Split(Notes, "\r\n?|\n")
            Dim Raw = Line.Trim()
            If Raw.StartsWith("```", StringComparison.Ordinal) Then
                InCode = Not InCode
                Continue For
            End If
            If Raw = "" Then Continue For
            Dim Block As New TextBlock With {.FontSize = 17, .TextWrapping = TextWrapping.Wrap,
                .Margin = New Thickness(0, 3, 0, 4), .LineHeight = 26}
            If InCode Then
                Block.FontFamily = New FontFamily("Consolas, Microsoft YaHei UI")
                Block.Text = Line
            Else
                Dim Heading = Regex.Match(Raw, "^(#{1,6})\s+")
                Dim Bullet = Regex.Match(Raw, "^([-*+]|[0-9]+\.)\s+")
                If Heading.Success Then
                    Block.FontSize = If(Heading.Groups(1).Length <= 2, 20, 18)
                    Block.FontWeight = FontWeights.SemiBold
                    Block.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush2")
                    Block.Margin = New Thickness(0, 12, 0, 4)
                    Raw = Raw.Substring(Heading.Length)
                ElseIf Bullet.Success Then
                    Dim Row As New DockPanel With {.Margin = New Thickness(3, 0, 0, 0)}
                    Dim Marker = Bullet.Groups(1).Value
                    Dim Label As New TextBlock With {.Text = If(Marker.Length = 1, "•", Marker), .FontSize = 17,
                        .LineHeight = 26, .MinWidth = 24, .Margin = New Thickness(0, 3, 5, 0)}
                    Label.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush3")
                    Row.Children.Add(Label)
                    Row.Children.Add(Block)
                    Body.Children.Add(Row)
                    Raw = Raw.Substring(Bullet.Length)
                End If
                AddInlineText(Block, Raw)
            End If
            If Block.Parent Is Nothing Then Body.Children.Add(Block)
        Next
        Return Body
    End Function

    Private Sub AddInlineText(Block As TextBlock, Text As String)
        If Not InlinePattern.IsMatch(Text) Then
            Block.Text = Text
            Return
        End If
        Dim Offset = 0
        For Each Token As Match In InlinePattern.Matches(Text)
            If Token.Index > Offset Then Block.Inlines.Add(New Run(Text.Substring(Offset, Token.Index - Offset)))
            Dim Value = Token.Value
            If Value.StartsWith("`") Then
                Block.Inlines.Add(New Run(Value.Substring(1, Value.Length - 2)) With {
                    .FontFamily = New FontFamily("Consolas, Microsoft YaHei UI"), .Background = Brushes.AliceBlue})
            ElseIf Value.StartsWith("[") Then
                Dim SplitAt = Value.IndexOf("](", StringComparison.Ordinal)
                Dim Url = Value.Substring(SplitAt + 2, Value.Length - SplitAt - 3)
                Dim Link As New Hyperlink(New Run(Value.Substring(1, SplitAt - 1))) With {.ToolTip = Url}
                AddHandler Link.Click, Sub() OpenWebsite(Url)
                Block.Inlines.Add(Link)
            ElseIf Value.StartsWith("**") OrElse Value.StartsWith("__") Then
                Block.Inlines.Add(New Bold(New Run(Value.Substring(2, Value.Length - 4))))
            Else
                Block.Inlines.Add(New Italic(New Run(Value.Substring(1, Value.Length - 2))))
            End If
            Offset = Token.Index + Token.Length
        Next
        If Offset < Text.Length Then Block.Inlines.Add(New Run(Text.Substring(Offset)))
    End Sub
End Module
