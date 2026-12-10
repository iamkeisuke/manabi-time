using System.Windows;

namespace ManabiTime;

public partial class SettingsWindow : Window
{
    private readonly AppSettings? current;

    internal SettingsWindow(AppSettings? current)
    {
        this.current = current;
        InitializeComponent();

        MinutesInput.Text = (current?.PlayMinutes ?? 30).ToString();
        OperationInput.SelectedIndex = current?.Operation == CalculationOperation.Subtraction ? 1 : 0;
        QuestionCountInput.Text = (current?.QuestionCount ?? 5).ToString();
        IntroText.Text = current is null
            ? "はじめに、ゲームの時間と問題、保護者用の暗証番号を設定してください。"
            : "設定を保存すると、新しい設定でタイマーを最初から開始します。";
        PinLabel.Text = current is null
            ? "保護者用の暗証番号（4〜8桁の数字）"
            : "新しい暗証番号（変更する場合のみ。4〜8桁の数字）";
        Loaded += (_, _) => Activate();
    }

    internal AppSettings? Result { get; private set; }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(MinutesInput.Text, out int minutes)
            || minutes is < AppSettings.MinPlayMinutes or > AppSettings.MaxPlayMinutes)
        {
            ErrorText.Text = "ゲームの時間は1〜1440分で入力してください。";
            return;
        }

        if (!int.TryParse(QuestionCountInput.Text, out int count)
            || count is < AppSettings.MinQuestions or > AppSettings.MaxQuestions)
        {
            ErrorText.Text = "問題の数は1〜20問で入力してください。";
            return;
        }

        CalculationOperation operation = OperationInput.SelectedIndex == 1
            ? CalculationOperation.Subtraction
            : CalculationOperation.Addition;
        string pin = PinInput.Password;
        bool changePin = current is null || pin.Length > 0 || PinConfirmInput.Password.Length > 0;
        if (changePin)
        {
            if (!PinHasher.IsValidFormat(pin))
            {
                ErrorText.Text = "暗証番号は4〜8桁の数字で入力してください。";
                return;
            }

            if (pin != PinConfirmInput.Password)
            {
                ErrorText.Text = "暗証番号が確認用と一致しません。";
                return;
            }
        }

        Result = current is null
            ? AppSettings.Create(minutes, operation, count, pin)
            : (current with { PlayMinutes = minutes, Operation = operation, QuestionCount = count }) is var updated
                && changePin ? updated.WithPin(pin) : updated.Validated();
        DialogResult = true;
    }
}
