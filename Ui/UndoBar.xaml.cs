using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Tidewrench.Core;

namespace Tidewrench.Ui
{
    /// <summary>Плашка внизу страницы: «Перемещено в Корзину… [Вернуть]». Возврат — из Корзины на прежнее место.</summary>
    public partial class UndoBar : UserControl
    {
        List<string> _paths = new List<string>();
        Action<int> _restored;
        readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };

        public UndoBar()
        {
            InitializeComponent();
            _timer.Tick += (s, e) => Hide();
        }

        /// <summary>paths — что отправили в Корзину; restored — что сделать после возврата (обновить список).</summary>
        public void Show(string text, IEnumerable<string> paths, Action<int> restored)
        {
            _paths = paths.ToList(); _restored = restored;
            Msg.Text = text;
            UndoBtn.Visibility = _paths.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            UndoBtn.IsEnabled = true; UndoBtn.Content = Loc.L("undo.btn");
            Visibility = Visibility.Visible;
            _timer.Stop(); _timer.Start();
        }

        public void Hide() { _timer.Stop(); Visibility = Visibility.Collapsed; }

        void OnClose(object sender, RoutedEventArgs e) { Hide(); }

        async void OnUndo(object sender, RoutedEventArgs e)
        {
            UndoBtn.IsEnabled = false; UndoBtn.Content = Loc.L("undo.busy");
            var list = _paths.ToList();
            int n = await System.Threading.Tasks.Task.Run(() => Recycler.Restore(list));
            Msg.Text = n == list.Count ? Loc.L("undo.ok", Fmt.Plural(n, "p.file"))
                : n > 0 ? Loc.L("undo.part", n, list.Count)
                : Loc.L("undo.fail");
            UndoBtn.Visibility = Visibility.Collapsed;
            _timer.Stop(); _timer.Start();
            if (_restored != null) _restored(n);
        }
    }
}
