using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

internal sealed class JiggoChatWindow : Window
{
    private static readonly Brush Card = ColorBrush("#171A21");
    private static readonly Brush Edge = ColorBrush("#373D4B");
    private static readonly Brush Input = ColorBrush("#20242E");
    private static readonly Brush Text = ColorBrush("#F1F3F8");
    private static readonly Brush Muted = ColorBrush("#A9B3C3");
    private static readonly Brush Accent = ColorBrush("#9BAEFF");
    private static readonly Brush Dark = ColorBrush("#10182D");
    private static readonly Brush ErrorText = ColorBrush("#F3B4AD");
    private static readonly Uri Usage = new Uri("https://chatgpt.com/settings/usage");
    private readonly Window avatar;
    private readonly HttpClient http;
    private readonly JiggoSignIn signIn;
    private readonly JiggoResponses responses;
    private readonly List<JiggoMessage> history = new List<JiggoMessage>();
    private readonly Border panel;
    private readonly Border attachmentPanel;
    private readonly Polygon tail;
    private readonly TextBlock headerState, loginHint, feedback, empty, placeholder, plan, modelLabel, attachmentLabel;
    private readonly StackPanel onboarding, transcript;
    private readonly ScrollViewer scroll;
    private readonly Grid composer, composerTools;
    private readonly Image attachmentImage;
    private readonly TextBox editor;
    private readonly Button connect, send, accountButton, newChat, usageButton, modelButton, screenButton, clearAttachment;
    private CancellationTokenSource operation;
    private JiggoScreenshot attachment;
    private bool authorizing;
    private bool streaming;
    private bool loadingModels;
    private bool capturing;
    private bool closed;
    private bool positioning;

    internal JiggoChatWindow(Window avatar, HttpClient testHttp = null, string testFolder = null)
    {
        this.avatar = avatar;
        http = testHttp ?? JiggoSignIn.CreateHttpClient();
        signIn = new JiggoSignIn(http, testFolder);
        responses = new JiggoResponses(http, signIn);
        Owner = avatar;
        Title = "Jiggo Chat";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = 414;
        Height = 462;
        FontFamily = new FontFamily("Segoe UI");
        Foreground = Text;

        var stage = new Grid();
        var tailLayer = new Canvas { IsHitTestVisible = false };
        tail = new Polygon { Fill = Card, Stroke = Edge, StrokeThickness = 1 };
        tailLayer.Children.Add(tail);
        stage.Children.Add(tailLayer);
        panel = new Border
        {
            Margin = new Thickness(0, 0, 14, 0), Background = Card, BorderBrush = Edge,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(21), Padding = new Thickness(15, 12, 15, 12)
        };
        stage.Children.Add(panel);
        Content = stage;

        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.Child = body;

        var header = new DockPanel { LastChildFill = true, Margin = new Thickness(1, 2, 0, 11) };
        body.Children.Add(header);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);
        newChat = MakeButton("Neuer Chat", Input, Text);
        accountButton = MakeButton("Konto", Input, Text);
        var close = MakeButton("×", Input, Text);
        close.FontSize = 17;
        close.ToolTip = "Chat schließen (Esc)";
        AutomationProperties.SetName(close, "Chat schließen");
        foreach (var button in new[] { newChat, accountButton, close })
        {
            button.Margin = new Thickness(4, 0, 0, 0);
            buttons.Children.Add(button);
        }
        var heading = new StackPanel { Margin = new Thickness(2, 0, 0, 0) };
        heading.Children.Add(Label("Jiggo", 21, Text, FontWeights.SemiBold));
        headerState = Label("Textchat", 11, Muted);
        headerState.Margin = new Thickness(1, 3, 0, 0);
        heading.Children.Add(headerState);
        header.Children.Add(heading);

        var content = new Grid();
        Grid.SetRow(content, 1);
        body.Children.Add(content);
        scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        transcript = new StackPanel { Margin = new Thickness(0, 5, 5, 7) };
        scroll.Content = transcript;
        content.Children.Add(scroll);
        empty = Label("Schreib eine Nachricht.", 14, Muted);
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(empty);

        onboarding = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0) };
        onboarding.Children.Add(Label("Mit Jiggo chatten", 21, Text, FontWeights.SemiBold));
        loginHint = Label("Verbinde dein ChatGPT-Konto, um hier zu schreiben.", 14, Muted);
        loginHint.Margin = new Thickness(0, 8, 0, 16);
        onboarding.Children.Add(loginHint);
        connect = MakeButton("Weiter mit ChatGPT", Brushes.WhiteSmoke, Brushes.Black);
        connect.FontSize = 14;
        connect.Height = 40;
        connect.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(connect, "Weiter mit ChatGPT");
        onboarding.Children.Add(connect);
        content.Children.Add(onboarding);

        feedback = Label("", 12, Muted);
        feedback.Margin = new Thickness(2, 4, 2, 7);
        Grid.SetRow(feedback, 2);
        body.Children.Add(feedback);

        var bottom = new StackPanel();
        Grid.SetRow(bottom, 3);
        body.Children.Add(bottom);

        composerTools = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        composerTools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        composerTools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        modelButton = MakeButton("", Input, Text);
        modelButton.HorizontalContentAlignment = HorizontalAlignment.Left;
        modelButton.Margin = new Thickness(0, 0, 7, 0);
        modelLabel = Label("Modell wählen ▾", 12, Text, FontWeights.SemiBold);
        modelLabel.TextWrapping = TextWrapping.NoWrap;
        modelLabel.TextTrimming = TextTrimming.CharacterEllipsis;
        modelButton.Content = modelLabel;
        composerTools.Children.Add(modelButton);
        screenButton = MakeButton("Bildschirm zeigen", Input, Accent);
        screenButton.ToolTip = "Ein Bildschirmfoto für die nächste Nachricht aufnehmen";
        Grid.SetColumn(screenButton, 1);
        composerTools.Children.Add(screenButton);
        bottom.Children.Add(composerTools);

        var attachmentContents = new DockPanel { LastChildFill = true };
        attachmentImage = new Image
        {
            Width = 112, Height = 67, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(attachmentImage, Dock.Left);
        attachmentContents.Children.Add(attachmentImage);
        clearAttachment = MakeButton("×", Input, Text);
        clearAttachment.ToolTip = "Screenshot entfernen";
        AutomationProperties.SetName(clearAttachment, "Screenshot entfernen");
        clearAttachment.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(clearAttachment, Dock.Right);
        attachmentContents.Children.Add(clearAttachment);
        var attachmentDetails = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        attachmentLabel = Label("", 12, Text, FontWeights.SemiBold);
        attachmentDetails.Children.Add(attachmentLabel);
        attachmentDetails.Children.Add(new TextBlock
        {
            Text = "Wird mit dieser Nachricht gesendet.", Foreground = Muted, FontSize = 11,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0)
        });
        attachmentContents.Children.Add(attachmentDetails);
        attachmentPanel = new Border
        {
            Child = attachmentContents, Background = Input, BorderBrush = Edge, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11), Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 7),
            Visibility = Visibility.Collapsed
        };
        bottom.Children.Add(attachmentPanel);

        composer = new Grid();
        composer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        composer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var inputPanel = new Border
        {
            Background = Input, BorderBrush = Edge, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 7, 0)
        };
        var inputSurface = new Grid();
        editor = new TextBox
        {
            FontSize = 13, Foreground = Text, CaretBrush = Text, SelectionBrush = Accent,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(10, 10, 9, 9),
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 42, MaxHeight = 106,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxLength = 12000
        };
        AutomationProperties.SetName(editor, "Nachricht");
        placeholder = Label("Nachricht schreiben …", 13, Muted);
        placeholder.Margin = new Thickness(11, 11, 4, 0);
        placeholder.IsHitTestVisible = false;
        placeholder.VerticalAlignment = VerticalAlignment.Top;
        inputSurface.Children.Add(editor);
        inputSurface.Children.Add(placeholder);
        inputPanel.Child = inputSurface;
        composer.Children.Add(inputPanel);
        send = MakeButton("Senden", Accent, Dark);
        send.Height = 42;
        send.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(send, 1);
        composer.Children.Add(send);
        bottom.Children.Add(composer);

        var footer = new DockPanel { Margin = new Thickness(2, 6, 0, 0), LastChildFill = true };
        usageButton = MakeButton("Nutzung ↗", Brushes.Transparent, Accent);
        usageButton.Height = 24;
        DockPanel.SetDock(usageButton, Dock.Right);
        footer.Children.Add(usageButton);
        plan = Label("Nutzt deinen ChatGPT-Plan", 11, Muted);
        plan.VerticalAlignment = VerticalAlignment.Center;
        footer.Children.Add(plan);
        bottom.Children.Add(footer);

        connect.Click += async (sender, e) =>
        {
            if (authorizing) operation.Cancel();
            else await SignIn(signIn.Active);
        };
        send.Click += async (sender, e) =>
        {
            if (streaming) operation.Cancel();
            else await SendMessage();
        };
        editor.PreviewKeyDown += async (sender, e) =>
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                e.Handled = true;
                if (!streaming) await SendMessage();
            }
        };
        editor.TextChanged += (sender, e) => UpdateComposer();
        modelButton.Click += async (sender, e) => await ShowModels();
        screenButton.Click += async (sender, e) => await ChooseScreen();
        clearAttachment.Click += (sender, e) => { SetAttachment(null); Status(null); };
        accountButton.Click += (sender, e) => ShowAccounts();
        newChat.Click += (sender, e) => ClearChat();
        usageButton.Click += (sender, e) => Browse(Usage);
        close.Click += (sender, e) => Dismiss();
        PreviewKeyDown += (sender, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); }
        };
        if (avatar != null)
        {
            avatar.LocationChanged += FollowAvatar;
            avatar.SizeChanged += ResizeByAvatar;
        }
        Closed += (sender, e) =>
        {
            closed = true;
            if (operation != null) operation.Cancel();
            if (avatar != null)
            {
                avatar.LocationChanged -= FollowAvatar;
                avatar.SizeChanged -= ResizeByAvatar;
            }
            http.Dispose();
        };
        if (!string.IsNullOrEmpty(signIn.StorageNotice))
            Status(signIn.StorageNotice, true);
        Refresh();
    }

    internal async void Open()
    {
        if (closed)
            return;
        PlaceNearAvatar();
        if (!IsVisible)
            Show();
        Activate();
        if (signIn.Active != null && signIn.Active.CanChat() && operation == null)
        {
            editor.Focus();
            await LoadModels(false);
        }
    }

    internal void Dismiss()
    {
        SetAttachment(null);
        Hide();
    }

    private void FollowAvatar(object sender, EventArgs e) { SchedulePosition(); }
    private void ResizeByAvatar(object sender, SizeChangedEventArgs e) { SchedulePosition(); }

    private void SchedulePosition()
    {
        if (!IsVisible || positioning)
            return;
        positioning = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            positioning = false;
            if (IsVisible) PlaceNearAvatar();
        }));
    }

    private void PlaceNearAvatar()
    {
        if (avatar == null)
            return;
        Rect work = SystemParameters.WorkArea;
        var source = PresentationSource.FromVisual(avatar);
        if (source != null && source.CompositionTarget != null)
        {
            var monitor = Forms.Screen.FromHandle(new WindowInteropHelper(avatar).Handle).WorkingArea;
            var dpi = source.CompositionTarget.TransformFromDevice;
            work = new Rect(dpi.Transform(new Point(monitor.Left, monitor.Top)),
                            dpi.Transform(new Point(monitor.Right, monitor.Bottom)));
        }
        Width = Math.Min(414, Math.Max(290, work.Width - 16));
        Height = Math.Min(462, Math.Max(340, work.Height - 16));
        double availableLeft = avatar.Left - work.Left;
        double availableRight = work.Right - (avatar.Left + avatar.Width);
        bool toLeft = availableLeft > Width + 6 || availableLeft >= availableRight;
        double yAnchor = avatar.Top + 0.26 * avatar.Height;
        Left = Constrain(toLeft ? avatar.Left - Width : avatar.Left + avatar.Width,
                         work.Left + 6, work.Right - Width - 6);
        Top = Constrain(yAnchor - 100, work.Top + 8, work.Bottom - Height - 8);
        DrawTail(toLeft, Constrain(yAnchor - Top, 30, Height - 33));
    }

    private void DrawTail(bool toLeft, double height)
    {
        panel.Margin = toLeft ? new Thickness(0, 0, 14, 0) : new Thickness(14, 0, 0, 0);
        double edge = toLeft ? Width - 16 : 16;
        double tip = toLeft ? Width - 1 : 1;
        tail.Points = new PointCollection { new Point(edge, height - 11), new Point(tip, height + 1),
                                           new Point(edge, height + 12) };
    }

    private void Refresh()
    {
        var active = signIn.Active;
        bool ready = active != null && active.CanChat();
        bool idle = operation == null && !capturing;
        var model = responses.SelectedModel;
        onboarding.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        scroll.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        empty.Visibility = ready && transcript.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        composer.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        composerTools.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        attachmentPanel.Visibility = ready && attachment != null ? Visibility.Visible : Visibility.Collapsed;
        headerState.Text = streaming ? "ChatGPT antwortet" : ready ? "Mit ChatGPT verbunden" : "Textchat";
        loginHint.Text = authorizing ? "Bestätige die Anmeldung im Browser." :
            active != null && !string.IsNullOrEmpty(active.AccessToken)
                ? "Gib die Nutzung deines ChatGPT-Plans im Browser frei."
                : "Verbinde dein ChatGPT-Konto, um hier zu schreiben.";
        connect.Content = authorizing ? "Abbrechen" : "Weiter mit ChatGPT";
        AutomationProperties.SetName(connect, authorizing ? "Anmeldung abbrechen" : "Weiter mit ChatGPT");
        connect.IsEnabled = operation == null || authorizing;
        accountButton.IsEnabled = idle;
        newChat.IsEnabled = idle && (history.Count > 0 || attachment != null || editor.Text.Length > 0);
        modelLabel.Text = loadingModels ? "Modelle laden …" : (model == null ? "Modell wählen" : model.Name) + " ▾";
        modelButton.ToolTip = model == null ? "Ein ChatGPT-Modell wählen" : "Aktuelles Modell · " + model.Name;
        AutomationProperties.SetName(modelButton, model == null ? "Modell wählen" : "Modell wählen, aktuell " + model.Name);
        modelButton.IsEnabled = idle;
        screenButton.IsEnabled = idle && (model == null || model.AcceptsImages);
        screenButton.Content = attachment == null ? "Bildschirm zeigen" : "Neue Aufnahme";
        clearAttachment.IsEnabled = idle;
        usageButton.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        plan.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        UpdateComposer();
    }

    private void UpdateComposer()
    {
        bool hasInput = !string.IsNullOrWhiteSpace(editor.Text);
        placeholder.Visibility = editor.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        send.Content = streaming ? "Stopp" : "Senden";
        var model = responses.SelectedModel;
        send.IsEnabled = streaming || (operation == null && !capturing && hasInput &&
            (model != null || responses.Models.Count == 0) &&
            (attachment == null || model == null || model.AcceptsImages));
        editor.IsReadOnly = streaming;
    }

    private void Status(string message, bool error = false)
    {
        feedback.Text = message ?? "";
        feedback.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
        feedback.Foreground = error ? ErrorText : Muted;
    }

    private async Task SignIn(JiggoAccount account)
    {
        if (operation != null)
            return;
        var previous = signIn.Active;
        authorizing = true;
        using (var job = new CancellationTokenSource())
        {
            operation = job;
            Status(null);
            Refresh();
            try
            {
                var connected = await signIn.SignInAsync(account, job.Token, JiggoSignIn.OpenBrowser);
                if (closed) return;
                if (previous == null || previous.ClientId != connected.ClientId)
                    ClearChat();
                if (!connected.CanChat())
                    Status("Dein Konto ist angemeldet. Die Freigabe für den ChatGPT-Plan fehlt.", true);
                else if (!connected.Welcomed && IsVisible)
                {
                    Refresh();
                    MessageBox.Show(this, "Jiggo nutzt deinen ChatGPT-Plan für diese Unterhaltung. "
                        + "Deine Nutzung findest du in den ChatGPT-Einstellungen.", "ChatGPT verbunden",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    signIn.AcknowledgePlan();
                }
            }
            catch (Exception error) { if (!closed) Status(Explain(error, "Anmeldung"), true); }
            finally
            {
                operation = null;
                authorizing = false;
                if (!closed)
                {
                    Refresh();
                    if (signIn.Active != null && signIn.Active.CanChat() && IsVisible)
                        editor.Focus();
                }
            }
        }
        if (!closed && IsVisible) await LoadModels(false);
    }

    private async Task LoadModels(bool force)
    {
        var current = signIn.Active;
        if (closed || capturing || operation != null || current == null || !current.CanChat() ||
            (!force && responses.Models.Count > 0))
            return;
        using (var job = new CancellationTokenSource())
        {
            operation = job;
            loadingModels = true;
            Refresh();
            try
            {
                await responses.LoadModelsAsync(job.Token);
                if (!closed && responses.SelectedModel == null)
                    Status("Das gespeicherte Modell ist nicht verfügbar. Wähle ein anderes Modell.", true);
            }
            catch (Exception error) { if (!closed) Status(Explain(error, "Modellauswahl"), true); }
            finally
            {
                operation = null;
                loadingModels = false;
                if (!closed) Refresh();
            }
        }
    }

    private async Task ShowModels()
    {
        await LoadModels(false);
        if (closed || !IsVisible || operation != null || responses.Models.Count == 0) return;
        var selected = responses.SelectedModel;
        var menu = new ContextMenu { PlacementTarget = modelButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        foreach (var model in responses.Models)
        {
            string label = model.Name + (model.Slug == "gpt-6-luna" ? " · sparsam" : "");
            var item = new MenuItem { Header = label, IsChecked = selected != null && selected.Slug == model.Slug };
            item.Click += (sender, e) =>
            {
                try
                {
                    signIn.PreferModel(model.Slug);
                    if (attachment != null && !model.AcceptsImages)
                        Status("Dieses Modell kann keine Screenshots lesen. Wähle ein anderes Modell oder entferne das Bild.", true);
                    else
                        Status(null);
                    Refresh();
                }
                catch (Exception error) { Status(Explain(error, "Modellauswahl"), true); }
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var reload = new MenuItem { Header = "Modellliste aktualisieren" };
        reload.Click += async (sender, e) => await LoadModels(true);
        menu.Items.Add(reload);
        menu.IsOpen = true;
    }

    private async Task ChooseScreen()
    {
        if (capturing || operation != null) return;
        try
        {
            var displays = JiggoScreenCapture.Displays();
            if (displays.Count == 1)
            {
                await CaptureScreen(displays[0]);
                return;
            }
            var menu = new ContextMenu
            {
                PlacementTarget = screenButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Top
            };
            foreach (var display in displays)
            {
                var item = new MenuItem
                {
                    Header = display.Label + " · " + display.Bounds.Width + " × " + display.Bounds.Height
                };
                item.Click += async (sender, e) =>
                {
                    menu.IsOpen = false;
                    await CaptureScreen(display);
                };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }
        catch (Exception error) { if (!closed) Status(Explain(error, "Bildschirmaufnahme"), true); }
    }

    private async Task CaptureScreen(JiggoDisplay display)
    {
        if (closed || capturing || operation != null) return;
        capturing = true;
        double chatOpacity = Opacity;
        double avatarOpacity = avatar == null ? 1 : avatar.Opacity;
        Refresh();
        try
        {
            Opacity = 0;
            if (avatar != null) avatar.Opacity = 0;
            await Task.Delay(150);
            if (closed || !IsVisible) return;
            var capture = await Task.Run(() => JiggoScreenCapture.Capture(display));
            if (!closed && IsVisible)
            {
                SetAttachment(capture);
                Status(null);
            }
        }
        catch (Exception error)
        {
            if (!closed) Status(Explain(error, "Bildschirmaufnahme"), true);
        }
        finally
        {
            capturing = false;
            if (!closed)
            {
                Opacity = chatOpacity;
                if (avatar != null) avatar.Opacity = avatarOpacity;
                Refresh();
                if (IsVisible) editor.Focus();
            }
        }
    }

    private void SetAttachment(JiggoScreenshot screenshot)
    {
        attachmentImage.Source = screenshot == null ? null : screenshot.MakeThumbnail();
        attachment = screenshot;
        attachmentLabel.Text = screenshot == null ? "" : screenshot.Label + " · " + screenshot.Width + " × " + screenshot.Height;
        Refresh();
    }

    private async Task SendMessage()
    {
        string message = editor.Text.Trim();
        var account = signIn.Active;
        if (operation != null || capturing || message.Length == 0 || account == null || !account.CanChat())
            return;
        var screenshot = attachment;
        if (screenshot != null && responses.SelectedModel != null && !responses.SelectedModel.AcceptsImages) return;
        using (var job = new CancellationTokenSource())
        {
            operation = job;
            streaming = true;
            Status(null);
            editor.Clear();
            var user = new JiggoMessage("user", message);
            var text = new StringBuilder();
            var userBubble = AddMessage(message + (screenshot == null ? "" : "\n\n" + screenshot.Label + " angehängt"), true);
            var assistantBubble = AddMessage("…", false);
            var target = (TextBox)assistantBubble.Child;
            var flush = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
            flush.Tick += (sender, e) =>
            {
                if (text.Length > 0 && target.Text.Length != text.Length)
                    ShowStream(target, text.ToString());
            };
            var progress = new Progress<string>(delta =>
            {
                if (!closed && operation == job && !job.IsCancellationRequested)
                    text.Append(delta);
            });
            flush.Start();
            Refresh();
            try
            {
                string answer = await responses.SendAsync(history.Concat(new[] { user }),
                    screenshot == null ? null : screenshot.Jpeg, progress, job.Token);
                if (closed) return;
                ShowStream(target, answer);
                history.Add(user);
                history.Add(new JiggoMessage("assistant", answer));
                SetAttachment(null);
            }
            catch (Exception error)
            {
                if (closed) return;
                if (job.IsCancellationRequested && text.Length > 0)
                {
                    ShowStream(target, text.ToString());
                    history.Add(user);
                    history.Add(new JiggoMessage("assistant", text.ToString()));
                    SetAttachment(null);
                    Status("Antwort gestoppt.");
                }
                else
                {
                    transcript.Children.Remove(userBubble);
                    transcript.Children.Remove(assistantBubble);
                    editor.Text = message;
                    if (job.IsCancellationRequested) SetAttachment(null);
                    Status(job.IsCancellationRequested ? "Antwort gestoppt." : Explain(error, "Antwort"), !job.IsCancellationRequested);
                }
            }
            finally
            {
                flush.Stop();
                operation = null;
                streaming = false;
                if (!closed)
                {
                    Refresh();
                    if (IsVisible) editor.Focus();
                }
            }
        }
    }

    private Border AddMessage(string value, bool fromUser)
    {
        var box = new TextBox
        {
            Text = value, Foreground = Text, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Padding = new Thickness(0), TextWrapping = TextWrapping.Wrap, IsReadOnly = true, FontSize = 14,
            IsTabStop = false, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, SelectionBrush = Accent
        };
        var bubble = new Border
        {
            Child = box, CornerRadius = new CornerRadius(13), Background = fromUser ? ColorBrush("#263858") : Input,
            Padding = new Thickness(11, 8, 11, 8), Margin = new Thickness(fromUser ? 22 : 0, 3, fromUser ? 0 : 14, 7),
            HorizontalAlignment = fromUser ? HorizontalAlignment.Right : HorizontalAlignment.Left
        };
        transcript.Children.Add(bubble);
        scroll.ScrollToEnd();
        return bubble;
    }

    private void ShowStream(TextBox target, string value)
    {
        bool nearEnd = scroll.ScrollableHeight - scroll.VerticalOffset < 28;
        target.Text = value;
        if (nearEnd) scroll.ScrollToEnd();
    }

    private void ShowAccounts()
    {
        var menu = new ContextMenu { PlacementTarget = accountButton };
        var current = signIn.Active;
        foreach (var account in signIn.Accounts)
        {
            string email = string.IsNullOrWhiteSpace(account.Email) ? "ChatGPT-Konto" : account.Email;
            string suffix = account.ClientId.Length > 5 ? account.ClientId.Substring(account.ClientId.Length - 5) : account.ClientId;
            var item = new MenuItem { Header = email + " · " + suffix, IsChecked = current != null && account.ClientId == current.ClientId };
            item.Click += async (sender, e) =>
            {
                try
                {
                    signIn.Select(account);
                    if (current == null || account.ClientId != current.ClientId) ClearChat();
                    Refresh();
                    await LoadModels(false);
                }
                catch (Exception error) { Status(Explain(error, "Kontowechsel"), true); }
            };
            menu.Items.Add(item);
        }
        var add = new MenuItem { Header = current == null ? "Weiter mit ChatGPT" : "Weiteres Konto verbinden" };
        add.Click += async (sender, e) => await SignIn(null);
        menu.Items.Add(add);
        if (current != null)
        {
            var reconnect = new MenuItem { Header = "Erneut verbinden" };
            reconnect.Click += async (sender, e) => await SignIn(current);
            menu.Items.Add(reconnect);
            var signOut = new MenuItem { Header = "Von Jiggo abmelden" };
            signOut.IsEnabled = !string.IsNullOrEmpty(current.AccessToken);
            signOut.Click += async (sender, e) => await Disconnect();
            menu.Items.Add(signOut);
        }
        menu.IsOpen = true;
    }

    private async Task Disconnect()
    {
        if (operation != null) return;
        using (var job = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
        {
            operation = job;
            Status("Anmeldung wird getrennt …");
            Refresh();
            try
            {
                bool revoked = await signIn.SignOutAsync(job.Token);
                if (closed) return;
                ClearChat();
                Status(revoked ? "Von Jiggo abgemeldet." :
                    "Lokal abgemeldet. In den ChatGPT-Einstellungen kannst du die Verbindung vollständig trennen.", !revoked);
            }
            catch (Exception error)
            {
                if (!closed)
                {
                    if (signIn.Active != null && !signIn.Active.CanChat()) ClearChat();
                    Status(Explain(error, "Abmeldung"), true);
                }
            }
            finally
            {
                operation = null;
                if (!closed) Refresh();
            }
        }
    }

    private void ClearChat()
    {
        history.Clear();
        transcript.Children.Clear();
        editor.Clear();
        SetAttachment(null);
        Status(null);
        Refresh();
    }

    private void Browse(Uri uri)
    {
        try { JiggoSignIn.OpenBrowser(uri); }
        catch (System.ComponentModel.Win32Exception) { Status("Der Browser konnte nicht geöffnet werden.", true); }
    }

    private static string Explain(Exception error, string action)
    {
        var expected = error as JiggoChatError;
        if (expected != null) return expected.Message;
        if (error is OperationCanceledException) return action + " abgebrochen oder Zeit abgelaufen.";
        for (var cause = error; cause != null; cause = cause.InnerException)
        {
            var web = cause as WebException;
            if (web == null) continue;
            switch (web.Status)
            {
                case WebExceptionStatus.NameResolutionFailure:
                case WebExceptionStatus.ProxyNameResolutionFailure:
                    return "Windows konnte die ChatGPT-Adresse nicht auflösen. Prüfe die Internetverbindung und versuche es erneut.";
                case WebExceptionStatus.TrustFailure:
                    return "Windows konnte das ChatGPT-Zertifikat nicht prüfen. Prüfe Datum und Uhrzeit deines Laptops.";
                case WebExceptionStatus.SecureChannelFailure:
                    return "Die sichere HTTPS-Verbindung zu ChatGPT konnte nicht aufgebaut werden.";
                case WebExceptionStatus.ConnectFailure:
                    return "ChatGPT war von diesem Laptop aus nicht erreichbar. Versuche es erneut.";
            }
        }
        if (error is IOException || error is HttpRequestException) return "Die Verbindung zu ChatGPT wurde unterbrochen.";
        if (error is System.ComponentModel.Win32Exception)
            return action == "Bildschirmaufnahme" ? "Windows konnte den ausgewählten Bildschirm nicht aufnehmen." :
                                                   "Der Browser konnte nicht geöffnet werden.";
        return action + " konnte nicht abgeschlossen werden. Versuche es erneut.";
    }

    private static double Constrain(double value, double min, double max)
    {
        return Math.Max(min, Math.Min(max, value));
    }

    private static TextBlock Label(string value, double size, Brush brush, FontWeight? weight = null)
    {
        return new TextBlock { Text = value, FontSize = size, Foreground = brush,
                               FontWeight = weight ?? FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
    }

    private static Brush ColorBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static Button MakeButton(string text, Brush background, Brush foreground)
    {
        var edge = new FrameworkElementFactory(typeof(Border));
        edge.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        edge.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetBinding(ContentPresenter.MarginProperty, new Binding("Padding") { RelativeSource = RelativeSource.TemplatedParent });
        edge.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = edge };
        var hovered = new Trigger { Property = IsMouseOverProperty, Value = true };
        hovered.Setters.Add(new Setter(OpacityProperty, 0.80));
        template.Triggers.Add(hovered);
        var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(OpacityProperty, 0.45));
        template.Triggers.Add(disabled);
        return new Button
        {
            Content = text, Height = 29, Background = background, Foreground = foreground,
            Padding = new Thickness(9, 2, 9, 2), Template = template, FontSize = 12,
            Cursor = Cursors.Hand, Focusable = true
        };
    }
}
