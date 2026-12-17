using System.Windows;
using System.Windows.Controls;
using LittleSomeone.Core;

namespace LittleSomeone.Desktop;

internal sealed class FirstMeetingWindow : Window
{
    internal string CharacterName => NAME_INPUT.Text;
    internal string PlayerAddress => ADDRESS_INPUT.Text;
    internal PREFERRED_COLOR Color => COLOR_DROP.SelectedIndex switch
    {
        0 => PREFERRED_COLOR.RED,
        2 => PREFERRED_COLOR.GREEN,
        3 => PREFERRED_COLOR.YELLOW,
        4 => PREFERRED_COLOR.PURPLE,
        _ => PREFERRED_COLOR.BLUE
    };
    internal bool RoundEyes => EYES_DROP.SelectedIndex == 0;

    private readonly TextBox NAME_INPUT = new() { MaxLength = 24 };
    private readonly TextBox ADDRESS_INPUT = new() { MaxLength = 24 };
    private readonly ComboBox COLOR_DROP = new() { ItemsSource = new[] { "빨강", "파랑", "초록", "노랑", "보라" }, SelectedIndex = 1 };
    private readonly ComboBox EYES_DROP = new() { ItemsSource = new[] { "동그란 눈", "길쭉한 눈" }, SelectedIndex = 0 };

    internal FirstMeetingWindow()
    {
        Title = "Little Someone · 첫 만남";
        Width = 370;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        StackPanel form = new() { Margin = new Thickness(24) };
        form.Children.Add(new TextBlock { Text = "작은 빛이 깨어났습니다.", FontSize = 20, Margin = new Thickness(0, 0, 0, 8) });
        foreach ((string name, Control field) in new (string, Control)[] { ("몸 색상", COLOR_DROP), ("눈 모양", EYES_DROP), ("아이 이름", NAME_INPUT), ("아이가 부를 호칭", ADDRESS_INPUT) })
        {
            form.Children.Add(new Label { Content = name, Target = field, Padding = new Thickness(0, 8, 0, 3) });
            form.Children.Add(field);
        }
        Button start = new() { Content = "함께 지내기", IsDefault = true, Margin = new Thickness(0, 18, 0, 0), Padding = new Thickness(8) };
        start.Click += (_, _) =>
        {
            if (CharacterName.Any(char.IsControl) || PlayerAddress.Any(char.IsControl))
            {
                MessageBox.Show(this, "이름과 호칭은 한 줄로 입력해 주세요.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            DialogResult = true;
        };
        form.Children.Add(start);
        Content = form;
    }
}
