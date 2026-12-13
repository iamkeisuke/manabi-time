using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ManabiTime.Configuration;
using ManabiTime.Learning;
using ManabiTime.Learning.Ai;
using ManabiTime.Platform.Windows;

namespace ManabiTime.Presentation;

public partial class SettingsWindow : Window
{
    private const string MixedTag = "mixed";
    private static readonly string PinDigitsText = $"{PinHasher.MinLength}〜{PinHasher.MaxLength}桁の数字";

    private readonly AppSettings? current;
    private readonly bool initialized;
    private bool storedKeyExists;
    private bool deleteKeyRequested;
    private AiStatus aiStatus;
    private int checkVersion;

    internal SettingsWindow(AppSettings? current, AiStatus? currentAiStatus = null)
    {
        this.current = current;
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;

        MinutesInput.Text = (current?.PlayMinutes ?? AppSettings.DefaultPlayMinutes).ToString();
        LevelInput.ItemsSource = DifficultyLevel.Descriptions;
        LevelInput.SelectedIndex = (current?.Level ?? DifficultyLevel.Min) - DifficultyLevel.Min;
        QuestionCountInput.Text = (current?.QuestionCount ?? AppSettings.DefaultQuestionCount).ToString();
        IntroText.Text = current is null
            ? "はじめに、ゲームの時間と問題、保護者用の暗証番号を設定してください。"
            : "設定を保存すると、新しい設定でタイマーを最初から開始します。";
        PinLabel.Text = current is null
            ? $"保護者用の暗証番号（{PinDigitsText}）"
            : $"新しい暗証番号（変更する場合のみ。{PinDigitsText}）";

        QuestionMix mix = current?.Mix ?? QuestionMix.MathOnly;
        foreach (QuestionKind kind in QuestionKindExtensions.All)
        {
            ModeInput.Items.Add(new ComboBoxItem { Content = $"{kind.DisplayName()}だけ", Tag = kind });
        }

        ModeInput.Items.Add(new ComboBoxItem { Content = "まぜて出題（比率を指定）", Tag = MixedTag });
        ModeInput.SelectedIndex = mix.SingleKind is { } single ? (int)single : ModeInput.Items.Count - 1;
        MathWeightInput.Text = mix.Math.ToString();
        KanjiWeightInput.Text = mix.Kanji.ToString();
        StoryWeightInput.Text = mix.StoryReading.ToString();
        ExpositoryWeightInput.Text = mix.ExpositoryReading.ToString();
        ReadingQuestionsInput.Text = (current?.ReadingQuestionsPerPassage ?? AppSettings.DefaultReadingQuestionsPerPassage).ToString();
        ReadingCountInput.SelectedIndex = (int)(current?.ReadingCount ?? ReadingCountUnit.PerQuestion);

        EndpointInput.Text = current?.AiEndpoint ?? "";
        DeploymentInput.Text = current?.AiDeployment ?? "";
        aiStatus = AiStatus.NotConfigured;
        try
        {
            storedKeyExists = CredentialStore.Read(CredentialStore.AiKeyTarget) is not null;
        }
        catch (Win32Exception ex)
        {
            aiStatus = AiStatus.CredentialReadFailed(ex);
        }

        if (storedKeyExists && current?.HasAiEndpoint == true)
        {
            aiStatus = currentAiStatus ?? new AiStatus(AiAvailability.Unverified, "まだ確認していません。");
        }

        initialized = true;
        UpdateAiControls();
        Loaded += (_, _) => Activate();
    }

    internal AppSettings? Result { get; private set; }

    private bool IsMixed => ModeInput.SelectedItem is ComboBoxItem { Tag: MixedTag };

    private void ModeInput_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initialized)
        {
            UpdateAiControls();
        }
    }

    private void AiInput_Changed(object sender, RoutedEventArgs e)
    {
        if (!initialized)
        {
            return;
        }

        checkVersion++;
        aiStatus = HasCompleteAiInput()
            ? new AiStatus(AiAvailability.Unverified, "設定が変わりました。「接続を確認」で確かめられます。")
            : AiStatus.NotConfigured;
        UpdateAiControls();
    }

    private void DeleteKeyButton_Click(object sender, RoutedEventArgs e)
    {
        deleteKeyRequested = true;
        ApiKeyInput.Clear();
        AiInput_Changed(sender, e);
    }

    private async void CheckAiButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReadAiEndpoint(out string? endpoint, out string? deployment, out string? error))
        {
            ErrorText.Text = error;
            return;
        }

        string? key;
        try
        {
            key = ApiKeyInput.Password.Length > 0 ? ApiKeyInput.Password
                : storedKeyExists && !deleteKeyRequested ? CredentialStore.Read(CredentialStore.AiKeyTarget)
                : null;
        }
        catch (Win32Exception ex)
        {
            ErrorText.Text = AiStatus.CredentialReadFailed(ex).Message;
            return;
        }

        ErrorText.Text = "";
        AiConnection? connection = endpoint is null || deployment is null || string.IsNullOrEmpty(key)
            ? null
            : new AiConnection(endpoint, deployment, key);
        int version = ++checkVersion;
        aiStatus = connection is null ? AiStatus.NotConfigured : AiStatus.Checking;
        UpdateAiControls();
        if (connection is null)
        {
            return;
        }

        CheckAiButton.IsEnabled = false;
        AiStatus result = await AiStatus.CheckAsync(connection, AiHttp.Client, CancellationToken.None);
        CheckAiButton.IsEnabled = true;
        if (version == checkVersion)
        {
            aiStatus = result;
            UpdateAiControls();
        }
    }

    private void UpdateAiControls()
    {
        bool canUse = aiStatus.CanUse;
        foreach (ComboBoxItem item in ModeInput.Items)
        {
            item.IsEnabled = item.Tag is not QuestionKind kind || !kind.IsAiGenerated() || canUse;
        }

        MixPanel.Visibility = IsMixed ? Visibility.Visible : Visibility.Collapsed;
        foreach (TextBox input in new[] { KanjiWeightInput, StoryWeightInput, ExpositoryWeightInput })
        {
            input.IsEnabled = canUse;
        }

        bool selectionUsesAi = ModeInput.SelectedItem is ComboBoxItem { Tag: QuestionKind selected }
            ? selected.IsAiGenerated()
            : TryReadMix(out QuestionMix? mix, out _) && mix!.UsesAi;
        AiUnavailableNote.Visibility = !canUse && selectionUsesAi ? Visibility.Visible : Visibility.Collapsed;

        ApiKeyLabel.Text = storedKeyExists && !deleteKeyRequested
            ? "APIキー（登録済み。変更する場合のみ入力）"
            : "APIキー";
        DeleteKeyButton.IsEnabled = storedKeyExists && !deleteKeyRequested;
        AiStatusText.Text = $"状態：{aiStatus.Message}";
        AiStatusText.Foreground = aiStatus.Availability switch
        {
            AiAvailability.Available => Brushes.DarkGreen,
            AiAvailability.Invalid or AiAvailability.NotConfigured => Brushes.DarkRed,
            _ => Brushes.DimGray
        };
    }

    private bool HasCompleteAiInput() =>
        EndpointInput.Text.Trim().Length > 0
        && DeploymentInput.Text.Trim().Length > 0
        && (ApiKeyInput.Password.Length > 0 || (storedKeyExists && !deleteKeyRequested));

    private bool TryReadAiEndpoint(out string? endpoint, out string? deployment, out string? error)
    {
        endpoint = null;
        deployment = null;
        error = null;
        string endpointText = EndpointInput.Text.Trim();
        string deploymentText = DeploymentInput.Text.Trim();
        if (endpointText.Length == 0 && deploymentText.Length == 0)
        {
            return true;
        }

        if (!AiEndpoint.TryNormalize(endpointText, out string normalized))
        {
            error = "エンドポイントは https:// で始まるURLで入力してください。";
            return false;
        }

        if (!AiEndpoint.IsValidDeployment(deploymentText))
        {
            error = "デプロイ名は英数字と - _ . で入力してください（64文字まで）。";
            return false;
        }

        endpoint = normalized;
        deployment = deploymentText;
        return true;
    }

    private bool TryReadMix(out QuestionMix? mix, out string? error)
    {
        mix = null;
        error = null;
        if (ModeInput.SelectedItem is ComboBoxItem { Tag: QuestionKind kind })
        {
            mix = QuestionMix.Single(kind);
            return true;
        }

        int[] weights = new int[4];
        TextBox[] inputs = [MathWeightInput, KanjiWeightInput, StoryWeightInput, ExpositoryWeightInput];
        for (int i = 0; i < inputs.Length; i++)
        {
            if (!TryReadInt(inputs[i], 0, QuestionMix.MaxWeight, out weights[i]))
            {
                error = $"比率は0〜{QuestionMix.MaxWeight}の数字で入力してください。";
                return false;
            }
        }

        mix = new QuestionMix(weights[0], weights[1], weights[2], weights[3]);
        if (!mix.IsValid)
        {
            error = "比率は、どれか1つ以上を1以上にしてください。";
            return false;
        }

        return true;
    }

    private static bool TryReadInt(TextBox input, int min, int max, out int value) =>
        int.TryParse(input.Text, out value) && value >= min && value <= max;

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReadInt(MinutesInput, AppSettings.MinPlayMinutes, AppSettings.MaxPlayMinutes, out int minutes))
        {
            ErrorText.Text = $"ゲームの時間は{AppSettings.MinPlayMinutes}〜{AppSettings.MaxPlayMinutes}分で入力してください。";
            return;
        }

        if (!TryReadInt(QuestionCountInput, LearningSession.MinQuestions, LearningSession.MaxQuestions, out int count))
        {
            ErrorText.Text = $"問題の数は{LearningSession.MinQuestions}〜{LearningSession.MaxQuestions}問で入力してください。";
            return;
        }

        if (!TryReadMix(out QuestionMix? mix, out string? mixError))
        {
            ErrorText.Text = mixError;
            return;
        }

        if (!TryReadInt(ReadingQuestionsInput, QuestionPlanner.MinReadingQuestionsPerPassage,
                QuestionPlanner.MaxReadingQuestionsPerPassage, out int readingQuestions))
        {
            ErrorText.Text = "1つの文章の設問の数は"
                + $"{QuestionPlanner.MinReadingQuestionsPerPassage}〜{QuestionPlanner.MaxReadingQuestionsPerPassage}問で入力してください。";
            return;
        }

        if (!TryReadAiEndpoint(out string? endpoint, out string? deployment, out string? aiError))
        {
            ErrorText.Text = aiError;
            return;
        }

        int level = LevelInput.SelectedIndex + DifficultyLevel.Min;
        string pin = PinInput.Password;
        bool changePin = current is null || pin.Length > 0 || PinConfirmInput.Password.Length > 0;
        if (changePin)
        {
            if (!PinHasher.IsValidFormat(pin))
            {
                ErrorText.Text = $"暗証番号は{PinDigitsText}で入力してください。";
                return;
            }

            if (pin != PinConfirmInput.Password)
            {
                ErrorText.Text = "暗証番号が確認用と一致しません。";
                return;
            }
        }

        try
        {
            if (ApiKeyInput.Password.Length > 0)
            {
                CredentialStore.Write(CredentialStore.AiKeyTarget, ApiKeyInput.Password);
            }
            else if (deleteKeyRequested)
            {
                CredentialStore.Delete(CredentialStore.AiKeyTarget);
            }
        }
        catch (Exception ex) when (ex is Win32Exception or ArgumentException)
        {
            ErrorText.Text = $"APIキーを資格情報マネージャーに保存できませんでした（{ex.Message}）。";
            return;
        }

        AppSettings baseSettings = current is null
            ? AppSettings.Create(minutes, level, count, pin)
            : changePin ? current.WithPin(pin) : current;
        Result = (baseSettings with
        {
            PlayMinutes = minutes,
            Level = level,
            QuestionCount = count,
            Mix = mix!,
            ReadingCount = (ReadingCountUnit)ReadingCountInput.SelectedIndex,
            ReadingQuestionsPerPassage = readingQuestions,
            AiEndpoint = endpoint,
            AiDeployment = deployment
        }).Validated();
        DialogResult = true;
    }
}
