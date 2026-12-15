// core.txt. SettingsPage.cs — страница «Настройки»: общие настройки экосистемы и настройки каждого приложения.
// Свои настройки приложение присылает через хаб состоянием «<приложение>.settings» (описание — в kit.txt,
// hub/PROTOCOL.md), а core.txt рисует их общими элементами. Поэтому у всех приложений они выглядят одинаково,
// и новое приложение получает страницу настроек, ничего не рисуя само.
// Пункт с полем section показывается не на странице приложения, а на общей: «Игры» (games) или «Общие» — группы
// «Запуск и обновления» (startup) и «Связь между приложениями» (family). Здесь же страницы «Клавиши»
// и «Оформление Windows» (моды dev.txt для Windhawk, сама работа с Windhawk — в Windhawk.cs).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Threading.Tasks;

namespace DevTxt.Core
{
    static class Autostart
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "core.txt";

        public static bool Enabled
        {
            get
            {
                try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key)) return k != null && k.GetValue(Name) != null; }
                catch { return false; }
            }
        }

        // Запуск вместе с Windows — тихо, в трее. Меняется только по переключателю в настройках.
        public static void Set(bool on) { Set(on, System.Reflection.Assembly.GetExecutingAssembly().Location); }

        // exe — какой файл запускать: при установке core.txt это уже его постоянное место
        public static void Set(bool on, string exe)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key))
                {
                    if (on) k.SetValue(Name, "\"" + exe + "\" --tray");
                    else k.DeleteValue(Name, false);
                }
            }
            catch { }
        }
    }

    class SettingsPage : Page
    {
        public SettingsPage(MainWindow w) : base(w) { }

        static double Num(object v, double fallback)
        {
            try { return v == null ? fallback : Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return fallback; }
        }
        static object Get(Dictionary<string, object> d, string key) { object v; return d.TryGetValue(key, out v) ? v : null; }
        static bool Same(object a, object b) { return Convert.ToString(a, CultureInfo.InvariantCulture) == Convert.ToString(b, CultureInfo.InvariantCulture); }

        // Раздел собирается заново, только когда изменился его состав (набор строк). Всё остальное меняется на месте:
        // тогда переключатель доезжает до конца, а фокус с клавиатуры остаётся там, где был.
        readonly List<Action> onFacts = new List<Action>();    // подписи, кнопки, кольцо цвета — сразу
        readonly List<Action> onValues = new List<Action>();   // положение переключателей и выбора — см. touched ниже
        string drawnSig;

        Dictionary<string, object> SettingsOf(string appId)
        {
            object data;
            w.States.TryGetValue(appId + ".settings", out data);
            return data as Dictionary<string, object>;
        }

        // Описание одной настройки приложения, как оно выглядит прямо сейчас; null — такой настройки нет
        Dictionary<string, object> FindItem(string appId, string key)
        {
            Dictionary<string, object> found = null;
            foreach (object g in Json.List(SettingsOf(appId), "groups"))
                foreach (object o in Json.List(g as Dictionary<string, object>, "items"))
                {
                    var it = o as Dictionary<string, object>;
                    if (it != null && Json.Str(it, "key") == key) found = it;
                }
            return found;
        }

        // Выбор из вариантов: короткие подписи встают в ряд справа, длинные или многочисленные — плашками под названием
        public static bool UseChips(IList<string> labels)
        {
            if (labels.Count > 4) return true;
            int total = 0;
            foreach (string s in labels)
            {
                if (s.Length > 18) return true;
                total += s.Length;
            }
            return total > 40;
        }

        // Всё, от чего зависит, из чего собрана строка настройки. Значение и подсказка сюда не входят — они меняются на месте.
        public static string ItemSig(Dictionary<string, object> it)
        {
            var parts = new List<string> { Json.Str(it, "key"), Json.Str(it, "type"), Json.Str(it, "label"), Json.Str(it, "unit"), Json.Str(it, "button"),
                Convert.ToString(Get(it, "min"), CultureInfo.InvariantCulture), Convert.ToString(Get(it, "max"), CultureInfo.InvariantCulture), Convert.ToString(Get(it, "step"), CultureInfo.InvariantCulture) };
            foreach (object o in Json.List(it, "options"))
            {
                var opt = o as Dictionary<string, object>;
                if (opt != null) parts.Add(Convert.ToString(Get(opt, "value"), CultureInfo.InvariantCulture) + "=" + Json.Str(opt, "label"));
            }
            return string.Join("\u0001", parts.ToArray());
        }

        void Item(AppEntry app, Dictionary<string, object> it) { Item(app, it, null); }

        // Одна настройка приложения — по её описанию. title — своё название вместо присланного.
        void Item(AppEntry app, Dictionary<string, object> it, string title)
        {
            string key = Json.Str(it, "key"), type = Json.Str(it, "type"), label = title ?? Json.Str(it, "label") ?? key, hint = Json.Str(it, "hint");
            if (key == null || type == null) return;
            object value = Get(it, "value");
            string appId = app.Id;
            Action<object> set = delegate(object v) { w.SendCommand(appId, "settings.set", Hub.Msg("key", key, "value", v)); };
            Func<Dictionary<string, object>> now = delegate { return FindItem(appId, key); };
            RowRef row = null;

            if (type == "switch")
            {
                var sw = new Switch(value is bool && (bool)value, delegate(bool on) { set(on); });
                row = Row(label, hint, sw.Root);
                onValues.Add(delegate { var cur = now(); if (cur != null) { object v = Get(cur, "value"); sw.Value = v is bool && (bool)v; } });
            }
            else if (type == "choice")
            {
                var vals = new List<object>();
                var labels = new List<string>();
                foreach (object o in Json.List(it, "options"))
                {
                    var opt = o as Dictionary<string, object>;
                    if (opt == null) continue;
                    vals.Add(Get(opt, "value"));
                    labels.Add(Json.Str(opt, "label") ?? Convert.ToString(Get(opt, "value"), CultureInfo.InvariantCulture));
                }
                if (vals.Count == 0) return;
                Func<int> current = delegate
                {
                    var cur = now();
                    object v = cur != null ? Get(cur, "value") : value;
                    return Math.Max(0, vals.FindIndex(delegate(object x) { return Same(x, v); }));
                };
                if (!UseChips(labels))
                {
                    var seg = new Seg(labels.ToArray(), current(), delegate(int i) { set(vals[i]); });
                    row = Row(label, hint, seg.Root);
                    onValues.Add(delegate { seg.Index = current(); });
                }
                else
                {
                    // Вариантов много или подписи длинные — все на виду, плашками под названием
                    var chips = new WrapPanel { Margin = new Thickness(-3, 8, -3, -3) };
                    var boxes = new List<Border>();
                    int chosen = current();
                    Action paint = delegate
                    {
                        for (int n = 0; n < boxes.Count; n++)
                        {
                            bool on = n == chosen;
                            var t = (TextBlock)boxes[n].Child;
                            t.Foreground = on ? Ui.Label : Ui.Label2;
                            t.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
                            boxes[n].Background = on ? Ui.GlassStrong : boxes[n].IsMouseOver ? Ui.GlassHover : Ui.GlassFill;
                            boxes[n].BorderBrush = on ? Ui.Rim : Brushes.Transparent;
                        }
                    };
                    for (int n = 0; n < vals.Count; n++)
                    {
                        int index = n;
                        var t = Ui.T(labels[n], Tokens.Size.Body, Ui.Label2, FontWeights.Normal);
                        t.VerticalAlignment = VerticalAlignment.Center;
                        var chip = new Border
                        {
                            Height = 28, CornerRadius = new CornerRadius(14), Padding = new Thickness(13, 0, 13, 1), Margin = new Thickness(3), BorderThickness = new Thickness(1),
                            Child = t, Cursor = Cursors.Hand
                        };
                        // Нажали — плашка выбрана сразу, не дожидаясь ответа приложения
                        Action pick = delegate { if (chosen == index) return; chosen = index; paint(); set(vals[index]); };
                        chip.MouseEnter += delegate { paint(); };
                        chip.MouseLeave += delegate { paint(); };
                        chip.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; pick(); };
                        Ui.Keyboard(chip, pick);
                        boxes.Add(chip);
                        chips.Children.Add(chip);
                    }
                    paint();
                    row = Row(label, hint, null, chips);
                    onValues.Add(delegate { int c = current(); if (c != chosen) { chosen = c; paint(); } });
                }
            }
            else if (type == "slider")
            {
                double min = Num(Get(it, "min"), 0), max = Num(Get(it, "max"), 100), step = Num(Get(it, "step"), 1);
                string unit = Json.Str(it, "unit") ?? "";
                var number = Ui.T("", Tokens.Size.Caption, Ui.Label2, FontWeights.Normal);
                number.VerticalAlignment = VerticalAlignment.Center; number.Margin = new Thickness(0, 0, 10, 0); number.MinWidth = 44; number.TextAlignment = TextAlignment.Right;
                Func<double, string> show = delegate(double v) { return v.ToString("0.##", CultureInfo.CurrentCulture) + (unit == "" ? "" : " " + unit); };
                var slider = new Slider(min, max, step, Num(value, min), app.Color, delegate(double v) { set(v); });
                number.Text = show(slider.Value);
                slider.Root.MouseMove += delegate { number.Text = show(slider.Value); };
                slider.Root.MouseLeftButtonDown += delegate { number.Text = show(slider.Value); };
                row = Row(label, hint, new StackPanel { Orientation = Orientation.Horizontal, Children = { number, slider.Root } });
                onValues.Add(delegate
                {
                    var cur = now();
                    if (cur == null || slider.Root.IsMouseCaptured) return;   // бегунок в руке — не выдёргиваем
                    slider.Value = Num(Get(cur, "value"), min);
                    number.Text = show(slider.Value);
                });
            }
            else if (type == "action")
            {
                var b = new Btn();
                b.Set(Json.Str(it, "button") ?? "Выполнить", null, true, delegate { w.SendCommand(appId, "settings.run", Hub.Msg("key", key)); });
                row = Row(label, hint, b.Root);
            }
            // Вид настройки, которого эта версия core.txt не знает, пропускается
            if (row != null) onFacts.Add(delegate { var cur = now(); if (cur != null) row.SetHint(Json.Str(cur, "hint")); });
        }

        // Чем сейчас показана замена: "install" — приложения нет, "soon" — его нет и ставить пока нечего, "open" — не
        // запущено, "item" — его настройка; null — такого приложения нет
        string ReplaceKind(string appId, string key, out Card card, out Dictionary<string, object> found)
        {
            found = null;
            card = w.Cards.Find(delegate(Card c) { return c.App.Id == appId; });
            if (card == null) return null;
            if (card.S.Installed) found = FindItem(appId, key);
            return ReplaceKindOf(card.App, card.S, found != null);
        }

        // То же по приложению и его состоянию — отдельно от поиска карточки, чтобы решение проверял --selftest.
        // Закрытое на доработку (soon) и не установленное — без кнопки, как на карточке: «Установить» поставила бы ту
        // версию, которую владелец убрал (у dock.txt релизы есть). Уже стоит — всё как у остальных
        internal static string ReplaceKindOf(AppEntry app, AppStatus s, bool hasItem)
        {
            if (!s.Installed) return app.Soon ? "soon" : "install";
            return hasItem ? "item" : "open";
        }

        // Кнопка, которая открывает приложение: пока оно запускается, она это и говорит
        void OpenButton(Btn b, Card card, string label, Color? tint)
        {
            Action paint = delegate
            {
                if (card.S.Launching) b.Set("Запускается…", null, false, null);
                else b.Set(label, tint, true, delegate { w.Open(card); });
            };
            paint();
            onFacts.Add(paint);
        }

        // Подсказка строки замены r (из Replaced), пока приложения нет (install), оно в разработке (soon) или не запущено
        // (open): своя у строки, если она есть, иначе общая. name — «smena.txt». Отдельно от рисования — для --selftest
        internal static string ReplaceHint(string[] r, string kind, string name)
        {
            if (kind == "install") return r.Length > 3 && r[3] != null ? r[3] : "Заменяет " + name + ". Пока его нет, работает то, что в Windows";
            // Без «он» и «она»: строки этой таблицы бывают и про smena.txt
            if (kind == "soon") return "Это будет делать " + name + ". Пока приложение в разработке, работает то, что в Windows";
            if (kind == "open") return r.Length > 4 && r[4] != null ? r[4] : name + " не запущен — пока он закрыт, работает то, что в Windows";
            return null;
        }

        // Одна замена r (из Replaced): настройка самого приложения под понятным названием; приложения нет — «Установить»
        // (а если оно в разработке — без кнопки), не запущено — «Открыть»
        void Replacement(string[] r)
        {
            string what = r[0], appId = r[1], key = r[2];
            Card card;
            Dictionary<string, object> found;
            string kind = ReplaceKind(appId, key, out card, out found);
            if (kind == null) return;
            string name = card.App.Name.ToLowerInvariant() + ".txt";
            if (kind == "install")
            {
                var b = new Btn();
                Action paint = delegate
                {
                    bool idle = card.S.Phase == Phase.Idle;
                    b.Set(idle ? "Установить" : "Установка…", idle ? (Color?)Ui.Accent : null, idle, delegate { w.InstallId(appId); });
                };
                paint();
                onFacts.Add(paint);
                Row(what, ReplaceHint(r, kind, name), b.Root);
            }
            else if (kind == "soon") Row(what, ReplaceHint(r, kind, name), null);   // кнопки нет
            else if (kind == "open")
            {
                var b = new Btn();
                OpenButton(b, card, "Открыть " + name, null);
                Row(what, ReplaceHint(r, kind, name), b.Root);
            }
            else Item(card.App, found, what + " — " + name);
        }

        // Какой раздел показан: «general», «games», «keys», «replace» или «app:<id>»
        public string Section = "general";
        string shownSection;

        // Пока человек только что нажал переключатель, его положение не трогаем: иначе ответ приложения приходит
        // посреди движения бегунка, и тот прыгает на место вместо того, чтобы доехать. Подписи и кнопки меняются сразу.
        DateTime touched = DateTime.MinValue;
        System.Windows.Threading.DispatcherTimer later;
        bool hooked;

        // Из чего сейчас должен состоять раздел. Пока это не изменилось, раздел не собирается заново.
        string Signature()
        {
            var parts = new List<string> { Section };
            if (Section == "general")
            {
                // Строки самого core.txt постоянны; меняются только пункты приложений, переехавшие сюда
                Moved(parts, CoreFamily.Startup);
                parts.Add("|");
                Moved(parts, CoreFamily.Kin);
                return string.Join("\u0002", parts.ToArray());
            }
            if (Section == "games")
            {
                Moved(parts, CoreFamily.Games);
                return string.Join("\u0002", parts.ToArray());
            }
            if (Section == "keys")
            {
                foreach (var r in w.KeyRows())
                    parts.Add(r.App + ":" + r.Key.Id + "=" + r.Key.Label + "=" + r.Key.Keys + "=" + r.Key.On + "=" + CoreFamily.ClashText(r) + "=" + w.AppHas(r.App, "show"));
                return string.Join("\u0002", parts.ToArray());
            }
            if (Section == "windows")
            {
                parts.Add(wh == null ? "?" : wh.Sig());
                parts.Add(whBusy ?? "");
                parts.Add(whStage ?? "");
                parts.Add(whConfirm ?? "");
                parts.Add(whNote ?? "");
                parts.Add(Windhawk.ShellStopped ? "stopped" : "");
                return string.Join("\u0002", parts.ToArray());
            }
            if (Section == "replace")
            {
                foreach (string[] r in Replaced)
                {
                    Card card;
                    Dictionary<string, object> found;
                    string kind = ReplaceKind(r[1], r[2], out card, out found);
                    parts.Add(kind == "item" ? ItemSig(found) : kind ?? "");
                }
                return string.Join("\u0002", parts.ToArray());
            }
            Card c = w.Cards.Find(delegate(Card x) { return "app:" + x.App.Id == Section; });
            if (c == null) return Section + "|none";
            var settings = SettingsOf(c.App.Id);
            if (settings == null) return Section + (!c.App.HasExe || !c.S.Installed ? "|none" : c.S.Running ? "|silent" : "|closed");
            foreach (object g in Json.List(settings, "groups"))
            {
                var group = g as Dictionary<string, object>;
                if (group == null) continue;
                parts.Add("#" + Json.Str(group, "title"));
                foreach (object i in Json.List(group, "items"))
                {
                    var it = i as Dictionary<string, object>;
                    if (it != null) parts.Add(ItemSig(it) + "@" + CoreFamily.SectionOf(it));
                }
            }
            return string.Join("\u0002", parts.ToArray());
        }

        // Пункты приложений для общей страницы section: по приложению, в порядке каталога
        List<KeyValuePair<AppEntry, List<Dictionary<string, object>>>> ByApp(string section)
        {
            return CoreFamily.ByApp(w.Cards.ConvertAll(delegate(Card c) { return c.App; }), delegate(string id) { return SettingsOf(id); }, section);
        }

        // В подпись раздела — из чего собраны группы приложений на общей странице
        void Moved(List<string> parts, string section)
        {
            foreach (var g in ByApp(section))
                foreach (var it in g.Value) parts.Add(g.Key.Id + ":" + ItemSig(it));
        }

        static string Name(AppEntry a) { return a.Name.ToLowerInvariant() + ".txt"; }

        // Группы приложений на общей странице: подпись со значком — чей пункт, под ней его строки
        void Groups(string section)
        {
            foreach (var g in ByApp(section))
            {
                Owner(g.Key, Name(g.Key));
                foreach (var it in g.Value) Item(g.Key, it);
            }
        }

        // Подписи приложений на открытой странице — чтобы прокрутить к ним (Reveal)
        readonly Dictionary<string, FrameworkElement> anchors = new Dictionary<string, FrameworkElement>();

        protected override void Owned(string appId, FrameworkElement caption) { if (appId != null && !anchors.ContainsKey(appId)) anchors[appId] = caption; }

        // Прокрутить открытую страницу к пунктам приложения appId: так приложение, которое открыло core.txt ради
        // своих пунктов («Открыть core.txt» в его окне), сразу их и показывает. Нет таких пунктов — страница как есть.
        public void Reveal(string appId)
        {
            if (appId == null || !anchors.ContainsKey(appId)) return;
            // Когда раздел уже разложен: подпись приложения — у верхнего края страницы
            Root.Dispatcher.BeginInvoke(new Action(delegate
            {
                double? y = OffsetOf(appId);
                if (y.HasValue) Root.ScrollToVerticalOffset(y.Value);
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // На сколько прокрутить раздел, чтобы подпись приложения appId встала у верхнего края; null — её нет.
        // Место считается по разметке, а не по экрану: строки в этот момент ещё могут подниматься волной (Motion.Stagger).
        public double? OffsetOf(string appId)
        {
            FrameworkElement at;
            if (appId == null || !anchors.TryGetValue(appId, out at)) return null;
            double y = stack.Margin.Top;
            foreach (UIElement child in stack.Children)
            {
                var fe = child as FrameworkElement;
                if (fe == null) continue;
                if (fe == at) return Math.Max(0, y + fe.Margin.Top - 8);
                y += fe.ActualHeight + fe.Margin.Top + fe.Margin.Bottom;
            }
            return null;
        }

        // Что из Windows меняют приложения: название, приложение, его настройка и, если общие слова не подходят, свои
        // подсказки — пока приложения нет (install) и пока оно не запущено (open); без них — общие (ReplaceHint).
        // dock.txt ничего не заменяет: он переключает родную панель задач Windows между компактной и обычной (taskbar).
        // Выбранный вид хранит сама Windows (TabletPostureTaskbar): он остаётся, когда dock.txt закрыт или удалён, —
        // поэтому слова не обещают, что без дока панель «как в Windows»
        internal static readonly string[][] Replaced =
        {
            new string[] { "Панель задач", "dock", "taskbar",
                "Компактной или обычной её переключает dock.txt",
                "dock.txt не запущен — откройте его, чтобы сменить вид панели задач. Выбранный вид остаётся и без него" },
            new string[] { "Переключение окон Alt+Tab", "smena", "replace" },
        };

        // ───────── Раздел — по текущему состоянию ─────────
        public void Render()
        {
            if (!hooked)
            {
                hooked = true;
                Root.PreviewMouseLeftButtonDown += delegate { touched = DateTime.UtcNow; };
                Root.PreviewKeyDown += delegate { touched = DateTime.UtcNow; };
            }
            // «Оформление Windows»: состояние Windhawk читается в фоне — при входе в раздел и не чаще раза в десять секунд
            if (Section == "windows" && (shownSection != Section || wh == null || DateTime.UtcNow - whReadAt > TimeSpan.FromSeconds(10))) ReadWindhawk();
            string sig = Signature();
            double wait = 400 - (DateTime.UtcNow - touched).TotalMilliseconds;
            bool same = sig == drawnSig && shownSection == Section;
            if (same || wait > 0 && shownSection == Section)
            {
                foreach (var a in onFacts.ToArray()) a();
                if (wait > 0)
                {
                    if (later == null) { later = new System.Windows.Threading.DispatcherTimer(); later.Tick += delegate { later.Stop(); Render(); }; }
                    later.Stop(); later.Interval = TimeSpan.FromMilliseconds(wait); later.Start();
                }
                else foreach (var a in onValues.ToArray()) a();
                return;
            }

            double offset = shownSection == Section ? Root.VerticalOffset : 0;
            shownSection = Section;
            drawnSig = sig;
            stack.Children.Clear();
            onFacts.Clear();
            onValues.Clear();
            anchors.Clear();
            if (Section == "replace") foreach (string[] r in Replaced) Replacement(r);
            else if (Section == "general") General();
            else if (Section == "games") GamesSection();
            else if (Section == "keys") KeysSection();
            else if (Section == "windows") WindowsSection();
            else AppSection();
            Root.ScrollToVerticalOffset(offset);
        }

        void General()
        {
            Title("Вид");
            Row("Акцентный цвет", "Один цвет для всех приложений — или свой у каждого", Swatches());
            onFacts.Add(PaintSwatches);
            var motion = new Switch(State.ReducedMotion, delegate(bool on) { w.SetTheme(null, on); });
            Row("Меньше движения", "Без пружин и плавных переходов во всех приложениях", motion.Root);

            // «Не беспокоить» ведёт core.txt: приложения узнают о нём из core.family
            Title("Не беспокоить");
            var focus = new Switch(State.Focus, delegate(bool on) { w.SetFocus(on, 0); });
            var focusRow = Row("Во всех приложениях dev.txt", FocusHint(), focus.Root);
            onFacts.Add(delegate { focusRow.SetHint(FocusHint()); });

            // Запуск и обновления: свои строки core.txt и пункты приложений с section: «startup». Над строками каждого —
            // подпись, чьи они: одна и та же «Запускать вместе с Windows» у каждого своя
            Title("Запуск и обновления");
            Owner(MainWindow.CoreSprite, "core.txt");
            var auto = new Switch(w.DemoMode ? true : Autostart.Enabled, delegate(bool on) { if (!w.DemoMode) Autostart.Set(on); });
            Row("Запускать вместе с Windows", "Тихо, в трее: приложения сразу видят друг друга и общие настройки", auto.Root);
            var tray = new Switch(State.Tray, delegate(bool on) { State.Tray = on; if (!w.DemoMode) State.Save(); });
            Row("Оставаться в трее после закрытия окна", "Иначе core.txt закрывается совсем, и связь между приложениями пропадает", tray.Root);
            var check = new Switch(State.AutoCheck, delegate(bool on) { State.AutoCheck = on; if (!w.DemoMode) State.Save(); });
            Row("Проверять обновления при запуске", "Свои и всех приложений dev.txt. Ставятся они только по вашему нажатию", check.Root);
            Groups(CoreFamily.Startup);

            // Связь между приложениями: один значок в трее и пункты с section: «family»
            Title("Связь между приложениями");
            Owner(MainWindow.CoreSprite, "core.txt");
            var one = new Switch(State.FamilyTray, delegate(bool on) { w.SetFamilyTray(on); });
            Row("Один значок в трее для всех приложений dev.txt", "Приложения прячут свои значки, а их быстрые действия — в меню значка core.txt", one.Root);
            Groups(CoreFamily.Kin);

            Title("Папка");
            var home = new Btn();
            var homeRow = Row("Все приложения в одной папке", "", home.Root);
            Action paintHome = delegate
            {
                int outside = w.OutsideCount();
                // Пока идёт перенос, кнопка не нажимается: второй перенос поверх первого не начнётся
                if (w.GatherBusy) home.Set("Переносится…", null, false, null);
                else if (outside > 0) home.Set("Собрать", Ui.Accent, true, delegate { w.GatherAll(); });
                else home.Set("Открыть папку", null, true, delegate { w.OpenHome(); });
                homeRow.SetHint(outside > 0
                    ? "Не в общей папке dev.txt: " + outside + ". Перенос закроет и снова запустит эти приложения; aura.txt остаётся там, куда её поставил установщик"
                    : "Приложения dev.txt лежат вместе, в папке программ dev.txt");
            };
            paintHome();
            onFacts.Add(paintHome);

            onValues.Add(delegate
            {
                motion.Value = State.ReducedMotion;
                focus.Value = State.Focus;
                auto.Value = w.DemoMode ? true : Autostart.Enabled;
                tray.Value = State.Tray;
                check.Value = State.AutoCheck;
                one.Value = State.FamilyTray;
            });
        }

        // Подсказка под «Не беспокоить»: что оно делает и, пока включено, до какого времени
        static string FocusHint()
        {
            if (!State.Focus) return "Когда включено, приложения молчат: без всплывающих уведомлений, карточек и напоминаний";
            DateTime? ends = CoreFamily.Ends(new FamilyState { Focus = true, FocusUntil = State.FocusUntil });
            return (ends.HasValue ? "Включено до " + CoreFamily.Until(ends.Value, DateTime.Now) : "Включено, пока вы не выключите")
                + " — приложения молчат: без всплывающих уведомлений, карточек и напоминаний";
        }

        // «Игры»: впереди ли сейчас игра, что делает в игре каждое приложение, и сценарии про игры
        void GamesSection()
        {
            var groups = ByApp(CoreFamily.Games);
            var now = new Status();
            var nowRow = Row("Игра на весь экран", null, now.Root);
            Action paintNow = delegate
            {
                FamilyState f = w.FamilyNow;
                bool game = f != null && f.Game;
                // «Как настроено ниже» — только если ниже что-то настроено: пункты приложений или включённый сценарий
                bool below = groups.Count > 0;
                foreach (var s in Scenarios.All) if (s.Game && State.Scenarios.Contains(s.Id)) below = true;
                now.Set(game ? "идёт" : "нет", game ? Status.Kind.Ok : Status.Kind.None);
                nowRow.SetHint(game
                    ? (string.IsNullOrEmpty(f.GameApp) ? "Окно на весь экран впереди" : f.GameApp + " — на весь экран") + (below ? ". Приложения ведут себя так, как настроено ниже" : "")
                    : "Сейчас её нет. Игрой считается любое окно на весь экран: игра, фильм, презентация");
            };
            paintNow();
            onFacts.Add(paintNow);

            Title("Приложения");
            if (groups.Count == 0)
                Row("Подключённые приложения пока ничего не настраивают для игр", "Когда приложение dev.txt умеет вести себя в игре по-своему, его настройка появляется здесь", null);
            Groups(CoreFamily.Games);

            Title("Сценарии");
            foreach (var s in Scenarios.All) if (s.Game) onFacts.Add(ScenarioRow(s));
        }

        // «Клавиши»: горячие клавиши всех подключённых приложений и что с чем совпало
        void KeysSection()
        {
            var rows = w.KeyRows();
            if (rows.Count == 0)
            {
                Row("Пока ни одно приложение не прислало свои сочетания",
                    "Приложения dev.txt присылают их сами. Если приложение запущено, а его сочетаний здесь нет, обновите его", null);
                return;
            }
            string current = null;
            foreach (var r in rows)
            {
                if (r.App == current) { KeyLine(r); continue; }
                current = r.App;
                string app = r.App;
                FrameworkElement edit = null;
                // Меняют сочетания в самом приложении: core.txt только открывает его на нужной странице
                if (w.AppHas(app, "show"))
                {
                    var b = new Btn();
                    b.Set("Изменить", null, true, delegate { w.ShowApp(app, "keys"); });
                    edit = b.Root;
                }
                Card c = w.Cards.Find(delegate(Card x) { return x.App.Id == app; });
                AppHeader(c != null ? c.App : null, r.Name, edit);
                KeyLine(r);
            }
        }

        // Одно сочетание: что делает и какими клавишами; совпавшее — с предупреждением. Выключенное ни с чем не спорит:
        // приглушённое название и одно слово справа, без плашек
        void KeyLine(KeyRow r)
        {
            if (!r.Key.On)
            {
                var off = Ui.T("выключено", Tokens.Size.Caption, Ui.Label3, FontWeights.Normal);
                Row(r.Key.Label, null, off).Label.Foreground = Ui.Label3;
                return;
            }
            var row = Row(r.Key.Label, null, KeyCaps(r.Key.Keys));
            string clash = CoreFamily.ClashText(r);
            if (clash == null) return;
            var note = new Status();
            note.Root.Margin = new Thickness(0, 5, 0, 0); note.Root.HorizontalAlignment = HorizontalAlignment.Left;
            note.Set(clash, Status.Kind.Warn);
            row.Text.Children.Add(note.Root);
        }

        // Сочетание клавишами, как на клавиатуре: Ctrl, Alt, S — отдельными плашками
        static FrameworkElement KeyCaps(string keys)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            var caps = CoreFamily.Caps(keys);
            if (caps.Count == 0) { line.Children.Add(Ui.T("не задано", Tokens.Size.Caption, Ui.Label3, FontWeights.Normal)); return line; }
            for (int i = 0; i < caps.Count; i++)
            {
                var t = Ui.T(caps[i], Tokens.Size.Caption, Ui.Label, FontWeights.SemiBold);
                t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(new Border
                {
                    MinWidth = 28, Height = 26, Padding = new Thickness(8, 0, 8, 1), Margin = new Thickness(i == 0 ? 0 : 4, 0, 0, 0),
                    CornerRadius = new CornerRadius(Tokens.Radius.Control), Background = Ui.Fill2, BorderBrush = Ui.Rim, BorderThickness = new Thickness(1, 1, 1, 2), Child = t
                });
            }
            return line;
        }

        // ───────── «Оформление Windows» ─────────
        WindhawkState wh;                       // что известно о Windhawk; null — ещё не прочитано
        bool whReading;
        DateTime whReadAt = DateTime.MinValue;
        string whConfirm;                       // ждём подтверждения: "install" или "restore"
        string whBusy;                          // идёт действие: "install" или "restore"
        string whStage;                         // что сейчас делается: скачиваю, жду разрешения…
        string whNote;                          // чем кончилось последнее действие
        bool whOk;

        // Что сейчас делает действие с модами («Останавливаю Проводник…»); null — действия нет. Пока оно идёт, core.txt
        // не закрывается: фоновый поток с Проводником умер бы вместе с процессом (MainWindow.Waiting)
        internal string WindhawkStage { get { return whBusy == null ? null : whStage ?? ""; } }

        // Чтение реестра и процессов — в фоне, не в потоке окна; в демо — выдуманное состояние сразу
        async void ReadWindhawk()
        {
            if (whReading) return;
            whReadAt = DateTime.UtcNow;
            if (w.DemoMode)
            {
                string kind = Environment.GetEnvironmentVariable("CORE_DEMO_WINDHAWK") ?? "";
                wh = Windhawk.Demo(kind);
                if (kind == "confirm" && wh.CanInstall && whBusy == null && whNote == null) whConfirm = "install";
                return;
            }
            whReading = true;
            WindhawkState got = null;
            try { got = await Task.Run(delegate { return Windhawk.Read(); }); }
            catch { got = new WindhawkState { Found = true, Problem = "Не удалось прочитать настройки Windhawk" }; }
            finally { whReading = false; }
            wh = got;
            if (Section == "windows" && Root.Visibility == Visibility.Visible) Render();
        }

        // Установить или вернуть: отдельный запуск core.txt с правами администратора (один запрос Windows на действие),
        // после согласия Проводник останавливается, помощник делает своё, и Проводник запускается снова. Перерисовывается
        // всё окно, а не только раздел: кнопка «Обновить core.txt» внизу ждёт, пока действие идёт
        async void WindhawkAct(string action)
        {
            if (whBusy != null) return;
            whConfirm = null;
            if (w.DemoMode) { whNote = "Это демо: ничего не меняется"; whOk = false; Render(); return; }
            int code = Windhawk.Failed;
            bool ran = false;   // Run начался: иначе упала отрисовка окна, и до модов дело не дошло
            // «Идёт действие» — только внутри try, вместе с первой отрисовкой: что бы ни упало (Run ничего не бросает, но
            // окно может), finally опустит флаг — иначе core.txt навсегда ждал бы конца действия, которого нет
            try
            {
                whBusy = action;
                whStage = action == "install" ? "Скачиваю моды…" : "Жду разрешения Windows…";
                whNote = null;
                w.RenderAll();
                var ui = Root.Dispatcher;
                Action<string> stage = delegate(string s)
                {
                    ui.BeginInvoke(new Action(delegate { if (whBusy != null) { whStage = s; w.RenderAll(); } }));
                };
                code = await Task.Run(delegate { ran = true; return Windhawk.Run(action, stage); });
            }
            catch (Exception e) { Journal.Write("моды Windhawk: " + e); code = Windhawk.Failed; }
            finally
            {
                whBusy = null;
                whStage = null;
            }
            if (ran) whNote = Windhawk.Said(code, action, out whOk);
            else { whNote = "Что-то пошло не так — подробности в core.log"; whOk = false; }
            whReadAt = DateTime.MinValue;   // что получилось — видно только по реестру: перечитываем
            ReadWindhawk();
            w.RenderAll();
            ShowIfShellDown();
        }

        internal const string ShellAgainFailed = "Проводник снова не запустился — подробности в core.log";

        // «Запустить Проводник»: действие с модами кончилось, а оболочка так и не поднялась (флаг и отметка остались).
        // Тот же запуск, что и после действия, — в фоне; пока он идёт, core.txt ждёт его, как действие с модами. Просит
        // сам человек (force): наш explorer.exe, зависший без оболочки, заменяется новым
        async void ShellAct()
        {
            if (whBusy != null || w.DemoMode) return;
            bool up = false;
            try
            {
                whBusy = "shell";
                whStage = "Запускаю Проводник…";
                whNote = null;
                w.RenderAll();
                up = await Task.Run(delegate { return Windhawk.StartAgain(true); });
            }
            catch (Exception e) { Journal.Write("Проводник: " + e); }
            finally
            {
                whBusy = null;
                whStage = null;
            }
            whOk = up;
            whNote = up ? "Проводник запущен" : ShellAgainFailed;
            w.RenderAll();
            ShowIfShellDown();
        }

        // Действие кончилось без Проводника: вместе с ним пропал и трей, а окно могли спрятать в него ещё до остановки
        // Проводника. Показываем окно на разделе с кнопкой «Запустить Проводник» — без него вернуть Проводник некому.
        // Так же — когда не удался возврат Проводника после прошлого запуска (MainWindow.WatchShell)
        internal void ShowIfShellDown()
        {
            if (!Windhawk.ShellStillDown()) return;
            w.ShowWindow();
            w.Go("windows");
        }

        // Проводник вернулся без нас (ShellCameBack): итог «не запустился» устарел — кнопки, к которой он отсылает, уже нет
        internal void ShellReturned()
        {
            if (ShellNoteStale(whNote)) whNote = null;
        }

        internal static bool ShellNoteStale(string note)
        {
            bool ok;
            return note != null && (note == Windhawk.Said(Windhawk.ShellDown, "install", out ok) || note == ShellAgainFailed);
        }

        static void OpenSite()
        {
            try { using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Windhawk.Site) { UseShellExecute = true })) { } } catch { }
        }

        void WindowsSection()
        {
            // Действие кончилось, а Проводник не поднялся: вернуть его — первое дело, кнопка первой строкой. Остальные
            // действия не выключаются: если Проводник не поднимают только что записанные моды, выход — «Вернуть как было»
            bool down = Windhawk.ShellStopped && whBusy == null;
            if (down)
            {
                var start = new Btn();
                start.Set("Запустить Проводник", Ui.Accent, true, ShellAct);
                Row("Проводник не запущен", "core.txt остановил его ради модов, а запустить снова не получилось", start.Root);
            }
            if (wh == null) { Row("Проверяю Windhawk…", null, null); return; }
            if (!wh.Found)
            {
                var site = new Btn();
                site.Set("Открыть windhawk.net", null, true, OpenSite);
                Row("Windhawk не найден", "Оформление ставится через Windhawk — бесплатную программу для настройки Windows. Установите её и вернитесь сюда: моды dev.txt core.txt поставит сам", site.Root);
                return;
            }
            if (wh.Problem != null) { Row(wh.Problem, "core.txt умеет работать только с обычной установкой Windhawk 1.7", null); return; }

            Title("Моды dev.txt");
            foreach (var m in wh.Ours)
            {
                var st = new Status();
                st.Set(Windhawk.LookText(m), m.Look == OurLook.Current ? Status.Kind.Ok : m.Look == OurLook.Newer ? Status.Kind.Warn : Status.Kind.None);
                var modRow = Row(m.Hint, "Мод «" + m.Name + "»", st.Root);
                if (wh.ShellOnly && m.Id == Windhawk.AppsId)
                {
                    // Пользователь сам ограничил Windhawk оболочкой (например, из-за античитов): мод «во всех программах» живёт только в Проводнике
                    var s = new Status();
                    s.Root.Margin = new Thickness(0, 5, 0, 0); s.Root.HorizontalAlignment = HorizontalAlignment.Left;
                    s.Set("Windhawk ограничен процессами оболочки — тёмные меню и размеры файлов работают только в Проводнике", Status.Kind.None);
                    modRow.Text.Children.Add(s.Root);
                }
            }
            if (wh.Missing.Count > 0)
                Row("Windhawk не пускает моды в: " + string.Join(", ", wh.Missing.ToArray()) + " — часть оформления там работать не будет", "Добавьте их в «Включить» в настройках Windhawk", null);
            if (wh.OriginalsOn.Count > 0)
            {
                var st = new Status();
                st.Set(wh.OriginalsOn.Count == 1 ? "выключится" : "выключатся", Status.Kind.Warn);
                Row("Ещё включены: " + string.Join(", ", wh.OriginalsOn.ToArray()), "Их заменяют моды dev.txt, а вместе с ними Проводник падает", st.Root);
            }

            Title("Установка");
            const string Caption = "Проводник перезапустится — открытые окна папок закроются; Windows спросит разрешение";
            string install = wh.AnyInstalled ? "Обновить моды dev.txt" : "Установить моды dev.txt";
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            Action<string, Color?, Action> add = delegate(string text, Color? accent, Action click)
            {
                var b = new Btn();
                b.Set(text, accent, whBusy == null, click);
                if (buttons.Children.Count > 0) b.Root.Margin = new Thickness(8, 0, 0, 0);
                buttons.Children.Add(b.Root);
            };
            string label, hint;
            if (whBusy != null)
            {
                label = whStage ?? "Подождите…";
                hint = whBusy == "shell" ? null : "Проводник вернётся сам, когда всё закончится";
            }
            else if (whConfirm != null)
            {
                string act = whConfirm;
                label = act == "restore" ? "Вернуть как было сейчас?" : wh.AnyInstalled ? "Обновить моды dev.txt сейчас?" : "Установить моды dev.txt сейчас?";
                hint = Caption;
                add("Отмена", null, delegate { whConfirm = null; Render(); });
                add(act == "restore" ? "Да, вернуть" : wh.AnyInstalled ? "Да, обновить" : "Да, установить", Ui.Accent, delegate { WindhawkAct(act); });
            }
            else
            {
                if (wh.Backup) add("Вернуть как было", null, delegate { whConfirm = "restore"; whNote = null; Render(); });
                if (wh.CanInstall) add(install, Ui.Accent, delegate { whConfirm = "install"; whNote = null; Render(); });
                Predicate<OurLook> any = delegate(OurLook l) { return wh.Ours.Exists(delegate(OurMod m) { return m.Look == l; }); };
                label = !wh.AnyInstalled ? "Моды dev.txt ещё не установлены"
                    : any(OurLook.Newer) ? "Есть обновление модов dev.txt"
                    : any(OurLook.Disabled) ? "Мод dev.txt выключен — установка включит его"
                    : any(OurLook.Missing) ? "Моды dev.txt установлены не все"
                    : wh.OriginalsOn.Count > 0 ? "Оригинальные моды снова включены"
                    : "Моды dev.txt установлены";
                hint = buttons.Children.Count > 0 ? Caption : null;
                if (wh.Legacy && !wh.AnyInstalled) hint = "«Вернуть как было» вернёт оформление, которое было до core.txt 0.10. " + Caption;
            }
            var row = Row(label, hint, buttons.Children.Count > 0 ? buttons : null);
            Action<string, Status.Kind> note = delegate(string text, Status.Kind kind)
            {
                var s = new Status();
                s.Root.Margin = new Thickness(0, 5, 0, 0); s.Root.HorizontalAlignment = HorizontalAlignment.Left;
                s.Set(text, kind);
                row.Text.Children.Add(s.Root);
            };
            if (whNote != null && whBusy == null) note(whNote, whOk ? Status.Kind.Ok : Status.Kind.Bad);
            if (wh.UiOpen) note("Открыто окно Windhawk — закройте его перед установкой", Status.Kind.Warn);
        }

        // Раздел одного приложения: то, что оно само прислало хабу
        void AppSection()
        {
            Card c = w.Cards.Find(delegate(Card x) { return "app:" + x.App.Id == Section; });
            if (c == null) return;
            var settings = SettingsOf(c.App.Id);
            if (settings == null)
            {
                if (!c.App.HasExe || !c.S.Installed) return;   // показывать нечего
                var b = new Btn();
                if (c.S.Running)
                {
                    OpenButton(b, c, "Открыть", null);
                    Row("Эта версия ещё не передаёт настройки в core.txt", "Пока они меняются в самом приложении", b.Root);
                }
                else
                {
                    OpenButton(b, c, "Запустить", c.App.Color);
                    Row("Приложение не запущено", "Его настройки появятся здесь, как только оно заработает", b.Root);
                }
                return;
            }
            // Пункты с полем section живут на общих страницах; здесь — свои и строка о том, куда ушли остальные
            var groups = CoreFamily.OwnGroups(settings);
            foreach (var g in groups)
            {
                if (!string.IsNullOrEmpty(g.Key)) Title(g.Key);
                foreach (var it in g.Value) Item(c.App, it);
            }
            var moved = CoreFamily.MovedTo(settings);
            if (moved.Count == 0) return;
            if (groups.Count > 0) Title("На общих страницах");
            Pointer(c.App, moved, groups.Count == 0);
        }

        // Строка-указатель: настройки приложения (все или часть), которые core.txt показывает на общих страницах рядом
        // с такими же у других приложений. Кнопка открывает страницу сразу на пунктах этого приложения.
        void Pointer(AppEntry app, List<string> moved, bool all)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            string appId = app.Id;
            Action<string, string> add = delegate(string label, string to)
            {
                var b = new Btn();
                b.Set(label, null, true, delegate { w.Go(to); Reveal(appId); });
                if (buttons.Children.Count > 0) b.Root.Margin = new Thickness(8, 0, 0, 0);
                buttons.Children.Add(b.Root);
            };
            if (moved.Contains(CoreFamily.Startup) || moved.Contains(CoreFamily.Kin)) add("Открыть «Общие»", "general");
            if (moved.Contains(CoreFamily.Games)) add("Открыть «Игры»", "games");
            Row(all ? "Настройки " + Name(app) + " — на общих страницах" : "Ещё настройки " + Name(app), CoreFamily.MovedHint(moved), buttons);
        }
    }
}
