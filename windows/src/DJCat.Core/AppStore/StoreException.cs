namespace DJCat.Core.AppStore;

/// <summary>应用市场里预料得到的失败，说明直接给人看。</summary>
public sealed class StoreException(string message, Exception? inner = null) : Exception(message, inner);
