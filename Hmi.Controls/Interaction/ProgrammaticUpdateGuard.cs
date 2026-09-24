namespace Hmi.Controls;

/// <summary>
/// 程序化回填防护。
/// <para>
/// 轮询值回填控件（<c>Slider.Value</c> / <c>ComboBox.SelectedIndex</c> 等）会同步触发控件的变更事件，
/// 而这些事件同时也是「用户操作 → 写 PLC」的入口。若不抑制，刷新会把刚读到的 PLC 值当成用户操作再写回去，
/// 并且每次都重置写入抑制窗口，表现为界面数值冻结或来回跳动。
/// </para>
/// <para>用法：<c>using (guard.BeginScope()) { 回填赋值 }</c>，事件处理器里判断 <see cref="IsSuppressed"/> 提前返回。</para>
/// </summary>
public sealed class ProgrammaticUpdateGuard
{
    private int _depth;

    /// <summary>当前是否处于程序化回填中（true = 控件事件由回填触发，应忽略）</summary>
    public bool IsSuppressed => Volatile.Read(ref _depth) > 0;

    /// <summary>进入抑制作用域，Dispose 时退出；支持嵌套。</summary>
    public IDisposable BeginScope()
    {
        Interlocked.Increment(ref _depth);
        return new Scope(this);
    }

    private sealed class Scope(ProgrammaticUpdateGuard owner) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Interlocked.Decrement(ref owner._depth);
        }
    }
}
