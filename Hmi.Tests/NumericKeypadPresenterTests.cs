using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Hmi.Controls;
using Hmi.Runtime.Views.Controls;

namespace Hmi.Tests;

public class NumericKeypadPresenterTests
{
    [Fact]
    public void Show_ThenEnter_CommitsAndHides()
    {
        RunSta(() =>
        {
            var (presenter, widget, owner) = CreatePresenter();
            double committed = -1;

            presenter.Show(widget, owner, 12.3, "数值输入", value => committed = value);

            Assert.True(presenter.IsOpen);
            Assert.True(presenter.IsEditing(widget));
            Assert.True(presenter.TryHandlePhysicalKey(Key.Enter));
            Assert.False(presenter.IsOpen);
            Assert.Equal(12.3, committed, 3);
        });
    }

    [Fact]
    public void Escape_CancelsWithoutCommit()
    {
        RunSta(() =>
        {
            var (presenter, widget, owner) = CreatePresenter();
            var committed = false;

            presenter.Show(widget, owner, 5, "数值输入", _ => committed = true);
            Assert.True(presenter.TryHandlePhysicalKey(Key.Escape));

            Assert.False(presenter.IsOpen);
            Assert.False(committed);
        });
    }

    [Fact]
    public void PhysicalDigit_SwitchesToInlineEditing_ThenEnterCommits()
    {
        RunSta(() =>
        {
            var (presenter, widget, owner) = CreatePresenter();
            double committed = -1;

            presenter.Show(widget, owner, 12.3, "数值输入", value => committed = value);

            Assert.True(presenter.TryHandlePhysicalKey(Key.D5));
            Assert.False(presenter.IsOpen);
            Assert.True(presenter.IsInlineEditing);

            Assert.True(presenter.TryHandlePhysicalKey(Key.Enter));
            Assert.False(presenter.IsInlineEditing);
            Assert.Equal(5, committed, 3);
        });
    }

    [Fact]
    public void Hide_IsIdempotent_AndContainsPointFollowsVisibility()
    {
        RunSta(() =>
        {
            var (presenter, widget, owner) = CreatePresenter();

            presenter.Hide();
            presenter.Hide();

            presenter.Show(widget, owner, 1, "数值输入", _ => { });
            Assert.True(presenter.ContainsPoint(new Point(10, 100)));
            presenter.Hide();
            Assert.False(presenter.ContainsPoint(new Point(10, 100)));
        });
    }

    private static (NumericKeypadPresenter Presenter, NumericWidget Widget, FrameworkElement Owner) CreatePresenter()
    {
        var root = new Canvas { Width = 1024, Height = 768 };
        var host = new Canvas { Width = 1024, Height = 768 };
        var screenHost = new Canvas { Width = 1024, Height = 768 };
        var view = new NumericKeypadView();
        var owner = new Border { Width = 200, Height = 60 };

        host.Children.Add(view);
        root.Children.Add(host);
        root.Children.Add(screenHost);
        root.Children.Add(owner);

        root.Measure(new Size(1024, 768));
        root.Arrange(new Rect(0, 0, 1024, 768));
        root.UpdateLayout();

        var presenter = new NumericKeypadPresenter(
            host, screenHost, new SystemKeypadSurfaceFactory(view), _ => { }, new FontFamily("Segoe UI"));
        var widget = new NumericWidget { Width = 200, Height = 60, Decimals = 1, Min = 0, Max = 100 };
        return (presenter, widget, owner);
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error != null) throw new InvalidOperationException(error.ToString(), error);
    }
}
