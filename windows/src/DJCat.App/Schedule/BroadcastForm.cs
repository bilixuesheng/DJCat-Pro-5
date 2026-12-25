using DJCat.App.Preferences;
using DJCat.App.Shell;
using DJCat.Core.Diagnostics;
using DJCat.Core.Schedule;
using DJCat.Core.Speech;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace DJCat.App.Schedule;

/// <summary>Broadcast Task 的表单。</summary>
internal sealed class BroadcastForm : TaskForm<BroadcastTask>
{
    private readonly EdgeSpeech _edge;
    private readonly Notice _notice;
    private readonly TextBox _name, _text;
    private readonly SecondsTimePicker _time;
    private readonly Func<Core.Settings.EquatableList<int>> _days;
    private readonly ComboBox _source, _voice = new() { Width = 260, DisplayMemberPath = nameof(Voice.Label) };
    private readonly ProgressRing _loading = new() { Width = 20, Height = 20, IsActive = false };
    private readonly NumberBox _repeat;
    private readonly Slider _volume;
    private string _file, _voiceId;
    private bool _hasVoices;

    public BroadcastForm(BroadcastTask task, EdgeSpeech edge, Notice notice)
    {
        (_edge, _notice, _file, _voiceId) = (edge, notice, task.File, task.Voice);
        Add("EDIT", "任务名称", _name = Line("任务名称", task.Name, "例如：中午报时"), "设置该播报任务的标题");
        Group("什么时候");
        Add("ALBUM", "播报时间", _time = Clock("播报时间", task.Time), "设置触发的具体时间(时:分:秒)");
        (var week, _days) = Week(task.Weeks);
        Add("CALENDAR", "重复频率", week, EveryWeek);
        Group("播什么");
        Add("MUSIC", "播报类型", _source = Choice("播报类型", BroadcastTask.SourceNames, (int)task.Source, 200), "选择音频来源或语音合成");
        Add("CHAT", "TTS内容", _text = Line("TTS内容", task.Text, "输入语音合成的文字内容"), "输入要被朗读的文本", () => Source is BroadcastSource.SystemSpeech or BroadcastSource.EdgeSpeech);
        Add("PEOPLE", "Edge TTS 音色", Voices(), "仅显示中文音色；加载音色和语音播报均需要联网", () => Source == BroadcastSource.EdgeSpeech);
        Add("FOLDER", "音频文件", File(), "选择本地 mp3/wav 文件", () => Source == BroadcastSource.File);
        Add("SYNC", "重复播放", _repeat = Number("重复播放", task.Repeat, 1, BroadcastTask.MostRepeats), "播报执行的次数");
        (var volume, _volume) = Volume(task.Volume);
        Add("VOLUME", "播报音量", volume, "设置当前任务的播放音量");
    }

    public override BroadcastTask Value => new(NameOr(_name), _time.Time, _days(), true, Source, _text.Text, _file, (int)_repeat.Value, (int)_volume.Value, _voiceId);

    private BroadcastSource Source => (BroadcastSource)_source.SelectedIndex;

    private (StackPanel View, Slider Slider) Volume(int volume)
    {
        var number = new TextBlock { Text = volume.ToString(), VerticalAlignment = VerticalAlignment.Center, MinWidth = 28, TextAlignment = TextAlignment.Right };
        var slider = new Slider { Width = 170, Value = volume, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, "播报音量");
        slider.ValueChanged += (_, e) =>
        {
            number.Text = ((int)e.NewValue).ToString();
            Touch();
        };
        return (new() { Orientation = Orientation.Horizontal, Spacing = 8, Children = { slider, number } }, slider);
    }

    private Button File()
    {
        var button = new Button { MaxWidth = 260 };
        Show();
        button.Click += async (_, _) =>
        {
            var picked = await Items.Pick(button, async window => (await new FileOpenPicker(window) { FileTypeFilter = { ".mp3", ".wav" } }.PickSingleFileAsync())?.Path);
            if (picked is null) return;
            _file = picked;
            Show();
            Touch();
        };
        return button;

        void Show()
        {
            button.Content = new TextBlock { Text = _file.Length > 0 ? Path.GetFileName(_file) : "选择文件", TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTipService.SetToolTip(button, _file.Length > 0 ? _file : null);
            AutomationProperties.SetName(button, _file.Length > 0 ? $"音频文件：{Path.GetFileName(_file)}" : "选择文件");
        }
    }

    /// <summary>选了 Edge TTS 才去问有哪些音色；问不到时留着已选的那个，点开列表再问一次。</summary>
    private StackPanel Voices()
    {
        AutomationProperties.SetName(_voice, "Edge TTS 音色");
        _voice.ItemsSource = new[] { new Voice(_voiceId, EdgeSpeech.NameOf(_voiceId)) };
        _voice.SelectedIndex = 0;
        _voice.SelectionChanged += (_, _) =>
        {
            if (_voice.SelectedItem is not Voice voice || voice.Id == _voiceId) return; // 换列表的途中有一刻什么都没选
            _voiceId = voice.Id;
            Touch();
        };
        _voice.DropDownOpened += (_, _) => Load();
        _voice.Loaded += (_, _) => Load();
        _source.SelectionChanged += (_, _) => Load();
        return new() { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _loading, _voice } };

        async void Load()
        {
            if (Source != BroadcastSource.EdgeSpeech || _hasVoices || _loading.IsActive) return;
            _loading.IsActive = true;
            try
            {
                var voices = await _edge.ChineseVoices();
                _hasVoices = true;
                var all = voices.Any(v => v.Id == _voiceId) ? voices.ToArray() : [new(_voiceId, EdgeSpeech.NameOf(_voiceId)), .. voices]; // 存着的音色下架了也留着，不悄悄换成别的
                _voice.ItemsSource = all;
                _voice.SelectedIndex = Array.FindIndex(all, v => v.Id == _voiceId);
            }
            catch (Exception e)
            {
                Log.Warn("中文音色加载失败", e);
                _notice(InfoBarSeverity.Error, "中文音色加载失败", $"请检查网络连接，当前保留音色“{EdgeSpeech.NameOf(_voiceId)}”。");
            }
            _loading.IsActive = false;
        }
    }
}
