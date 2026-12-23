using DJCat.Core.Diagnostics;
using DJCat.Core.Markdown;
using DJCat.Platform;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Markdown;

/// <summary>正文里的一张图片：一个图片像素占一个逻辑像素，比正文宽就缩小，从不放大。没显示出来时写明原因。</summary>
internal sealed partial class PictureView : Grid
{
    public PictureView(PictureBlock picture, Pictures pictures, TextBlock note)
    {
        var name = picture.Alt.Length > 0 ? picture.Alt : ImageAddress.Parse(picture.Source, "").Name;
        Children.Add(note);
        note.Text = $"⏳ {name}";
        var load = pictures.Load(picture.Source);
        if (load.IsCompletedSuccessfully) Show(load.Result); // 切换全屏和窗口化时不闪一下占位
        else Wait();

        async void Wait()
        {
            try { Show(await load); }
            catch (PictureException e) { note.Text = $"🖼  {e.Message}：{name}"; }
            catch (OperationCanceledException) { } // 投送关掉了
            catch (Exception e)
            {
                Log.Error("图片显示不出来", e);
                note.Text = $"🖼  无法读取图片：{name}";
            }
        }

        void Show(LoadedPicture loaded)
        {
            var image = new Image { Source = loaded.Source, Stretch = Stretch.Uniform, MaxWidth = loaded.Width, MaxHeight = loaded.Height, HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(image, name);
            Children.Clear();
            Children.Add(image);
        }
    }
}
