namespace DJCat.App.Shell;

/// <summary>
/// 主窗口藏久了会连页面一起关掉，下次打开重建。页面用它说现在关掉会不会丢东西；没有实现它的页面当作会丢，窗口就一直留着。
/// 在 <see cref="IDisposable.Dispose"/> 里断开对长期对象（设置、主页卡片……）的监听，不断开就放不掉。
/// </summary>
internal interface IReleasable : IDisposable
{
    bool CanRelease { get; }
}
