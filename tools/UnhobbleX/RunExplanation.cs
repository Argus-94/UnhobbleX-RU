// What went wrong with a saved benchmark run, in plain words: the [?] in the Benchmarks tab's Saved runs list (Benchmarks.cs) opens it.
// Built from the run's record (run.json: status, counters, the error lines in its note) and its launcher.log, which is read when the
// explanation opens, so runs saved by older panels that only kept a generic note still get the scene's own reason.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace UnhobbleX
{
    sealed class RunExplanation
    {
        public string Title;
        public readonly List<string> Happened = new List<string>(), Why = new List<string>(), Todo = new List<string>(), Log = new List<string>();

        public static bool HasProblem(BenchmarkRun r) { return r != null && !string.IsNullOrEmpty(r.Status) && r.Status != "Записано"; }

        static string Sec(double s) { return s.ToString(s < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + " s"; }
        static string Num(double v) { return v.ToString("0.0", CultureInfo.CurrentCulture); }
        // A number the game wrote (always with a dot), shown like the panel's own numbers.
        static string GameNumber(string text) { double v; return double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? Num(v) : text; }

        static string ReadLog(string folder)
        {
            try {
                string path = folder == null ? null : Path.Combine(folder, "launcher.log");
                if (path == null || !File.Exists(path)) return "";
                var info = new FileInfo(path);
                if (info.Length <= 2 * 1024 * 1024) return File.ReadAllText(path);
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {   // only the end of a very long log
                    stream.Seek(-2 * 1024 * 1024, SeekOrigin.End);
                    using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
                }
            } catch (Exception) { return ""; }
        }

        public static RunExplanation For(BenchmarkRun r, string folder)
        {
            var x = new RunExplanation();
            string note = r.Note ?? "", log = ReadLog(folder);
            bool gpu = r.PhysXProcessor == "GPU" || r.RequestedMode == "gpu";
            bool take = note.Contains("replay") || log.Contains("replay window") || log.Contains("replay-window");
            Match replayFailed = Regex.Match(log, @"replay failed: ([^\r\n]+)");
            string replayReason = replayFailed.Success ? replayFailed.Groups[1].Value.Trim() : null;
            if (replayReason == null) { var m = Regex.Match(note, @"(?:replay|take) failed\. ([^\r\n]+)"); if (m.Success) replayReason = m.Groups[1].Value.Trim(); }
            bool gameExited = Regex.IsMatch(log, @"The game exited|exited \(code|The demo exited");
            var gameAverage = Regex.Match(log, @"Average framerate: ([\d.,]+)");
            bool explained = false;

            if (r.Status == "Остановлено досрочно" || (r.StoppedEarly && r.Status != "Ошибка / частично"))
            {
                x.Title = "Остановлено до окончания";
                x.Happened.Add("Остановка была нажата примерно через " + Sec(r.ElapsedSeconds) + ". " + r.Frames.ToString("N0") + " кадров, записанных до этого момента, сохранены.");
                x.Why.Add("Остановленный запуск короче полного и может пропустить самую тяжёлую часть сцены, поэтому его средние значения могут отличаться от полного запуска.");
                x.Todo.Add("Сравнивайте его только с запусками, остановленными примерно в той же точке, либо запустите бенчмарк ещё раз и дайте ему закончиться.");
                explained = true;
            }
            else if (r.Status == "Неполные данные")
            {
                x.Title = "Записано, но часть данных отсутствует";
                x.Happened.Add("Запуск завершился, и оценка посчитана по " + r.Frames.ToString("N0") + " кадрам, но часть данных отсутствует или непригодна.");
                if (r.Restarts > 0) x.Why.Add("Счётчик кадров игры начал сначала " + (r.Restarts == 1 ? " один раз" : r.Restarts + " раз") + " во время записи. Это происходит, когда игра перезапускается или переподключается, "
                    + "например когда игра завершается и Steam запускает её снова или игра перезагружает графику. Кадры до и после оба попадают в результат.");
                if (r.LostFrames > 0) x.Why.Add(r.LostFrames.ToString("N0") + " кадр" + (r.LostFrames == 1 ? " был" : " были") + " пропущено. Обычно они поступали быстрее, чем панель успевала их прочитать (панель может наверстать до "
                    + Off.FramesN.ToString("N0") + " кадров за раз), например когда Windows или панель были заняты." + (take ? " Для записанного дубля сюда также входит разница между кадрами, подсчитанными дублем, и кадрами, полученными панелью." : ""));
                if (r.InvalidFrames > 0) x.Why.Add(r.InvalidFrames.ToString("N0") + " кадр" + (r.InvalidFrames == 1 ? " имело" : " имели") + " с непригодным временем кадра (нулевым или битым) и " + (r.InvalidFrames == 1 ? "was" : "были") + " пропущено.");
                if (x.Why.Count == 0) x.Why.Add("Запись запуска помечает часть данных как отсутствующую.");
                if (r.LostFrames + r.InvalidFrames > 0) x.Todo.Add("Если пропущенных кадров мало по сравнению с " + r.Frames.ToString("N0") + " записанными, средние значения всё ещё пригодны как ориентир.");
                if (r.Restarts > 0) x.Todo.Add("Посмотрите график времён кадров: нет ли там разрыва или скачка в месте перезапуска игры. Если по обе стороны запуск выглядит ровным, средние значения всё ещё пригодны как ориентир.");
                x.Todo.Add("Для чистого результата запустите ещё раз и не трогайте игру во время записи.");
                explained = true;
            }

            if (!explained && replayReason != null && Regex.IsMatch(replayReason, @"\bfocus\b|\bin front\b|to the front"))
            {
                x.Title = "Игра не была удержана впереди";
                x.Happened.Add("Дубль остановился: «" + replayReason + "”");
                x.Why.Add("На полном экране Metro: Last Light нормально работает только как активное окно. За другой программой оно мерцает и замедляется примерно до 15 FPS, "
                    + "поэтому дубль ждёт, пока игра окажется впереди, и останавливается, если фокус заберёт другая программа. Windows также не даст запускающейся игре получить фокус, "
                    + "пока вы работаете в другом окне, поэтому щелчка в другом месте во время запуска достаточно, чтобы игра осталась позади.");
                x.Todo.Add("Запустите ещё раз и не трогайте игру, пока она не закроется. Не щёлкайте другие окна во время её запуска (около 10 секунд).");
                x.Todo.Add("Если кнопка игры на панели задач мигает, щёлкните её: дубль начнётся, как только игра окажется впереди.");
                explained = true;
            }
            else if (!explained && replayReason != null)
            {
                x.Title = "Записанный дубль не проигрался как записанный";
                x.Happened.Add("Записанный дубль проверяет, что каждое скриптовое действие даёт свой эффект. Этот остановился на проверке: «" + replayReason + "”");
                x.Why.Add("Физика от запуска к запуску слегка различается, поэтому выстрел, авария или бросок иногда ложатся иначе. Когда проверка не пройдена, сцена проигралась не так, как в других запусках, "
                    + "поэтому его времена кадров несравнимы. Запуск сохранён для справки, но без оценки" + (r.Frames == 0 ? ", и времена кадров не сохранялись: учитываются только кадры внутри завершённого дубля." : "."));
                x.Todo.Add("Запустите ещё раз. Одна неудача обычно случайна.");
                x.Todo.Add("Если с одним и тем же сообщением не получается каждый раз, дубль больше не соответствует тому, как сцена играется на этом компьютере (после обновления игры или в этом режиме), и его нужно записать заново.");
                explained = true;
            }
            else if (!explained && note.Contains("не сообщил о завершённом интервале повтора"))
            {
                x.Title = "Записанный дубль не завершился";
                x.Happened.Add("Скриптовый дубль так и не дошёл до конца, поэтому полного участка для оценки не было.");
                x.Why.Add(gameExited ? "Игра закрылась до окончания дубля." : "Дубль остановился досрочно. Обычно это закрытие игры или потеря фокуса окном игры, из-за чего игра перестала рисовать.");
                x.Todo.Add("Запустите ещё раз и держите окно игры впереди, пока она не закроется сама.");
                explained = true;
            }

            if (!explained && r.Status == "Нет данных кадров")
            {
                x.Title = "Кадры не были записаны";
                x.Happened.Add("Запуск закончился без времён кадров, поэтому оценивать нечего.");
                if (gameExited && r.Frames == 0)
                    x.Why.Add("Игра закрылась примерно через " + Sec(r.ElapsedSeconds) + " после начала запуска, включая загрузку. "
                        + (r.WarmupSeconds > 0 ? "Запись начинается только через " + r.WarmupSeconds + " с после первого кадра игры (прогрев), поэтому игра закрылась до начала записи." : "Это было до начала записи.")
                        + " Если вы её не закрывали, скорее всего, она аварийно завершилась или не смогла загрузить сцену.");
                else
                    x.Why.Add("Кадры до панели не дошли. Либо UnhobbleX не установлен в эту игру (это видно на вкладке «Игры»), либо его перехват кадров не работает с тем, как эта игра рисует.");
                x.Todo.Add("Запустите ещё раз.");
                x.Todo.Add("Если повторится, запустите игру кнопкой «Играть» на вкладке «Игры» и проверьте, что она работает нормально и что вкладка «Игры» показывает UnhobbleX как установленный для неё.");
                explained = true;
            }

            if (!explained && note.Contains("не дошла до конца интервала записи"))
            {
                bool auto = r.AutoDetect && !r.Detected, builtIn = r.SceneId == "benchmark";
                x.Title = builtIn ? "Игра закрылась до окончания её бенчмарка" : "Игра закончилась раньше, чем интервал записи";
                x.Happened.Add("Запись использовала фиксированный интервал: " + r.WarmupSeconds + " с прогрева после первого кадра, затем до " + r.SegmentSeconds + " с. Игра закрылась после " + Sec(r.Seconds) + " записанных кадров, до окончания этого интервала.");
                // A built-in benchmark that runs to its end counts as complete however long the window is, so here the game closed some other way.
                if (builtIn) x.Why.Add("Встроенный бенчмарк, доходящий до конца, считается полным запуском, даже если заканчивается раньше интервала. "
                    + "В этот раз UnhobbleX не увидел признаков того, что бенчмарк завершился до закрытия игры. Если вы игру не закрывали, скорее всего, она аварийно завершилась или остановилась на полпути.");
                else if (auto) x.Why.Add("Автоматическое определение начала и конца было включено, но работа PhysX игры не найдена"
                    + (gpu ? ". С PhysX на видеокарте NVIDIA физика работает на видеокарте, вне поля зрения UnhobbleX, поэтому обнаруживать нечего" : "")
                    + ". Тогда панель возвращается к фиксированному интервалу, который длиннее этой сцены.");
                else x.Why.Add("Интервал задан длиннее, чем длится эта сцена.");
                if (r.Frames > 0) x.Why.Add("Папка «" + r.Frames.ToString("N0") + " кадров до этого момента сохранены (среднее " + Num(r.AverageFps) + " FPS"
                    + (gameAverage.Success ? "; собственный результат игры был " + GameNumber(gameAverage.Groups[1].Value) + " FPS" : "") + "), но запуск помечен как неудачный, потому что " + (builtIn ? "бенчмарк не завершился." : "он короче запланированного."));
                if (builtIn)
                {
                    x.Todo.Add("Запустите ещё раз и не трогайте игру, пока она не закроется сама.");
                    x.Todo.Add("Если она снова закроется рано, запустите игру кнопкой «Играть» на вкладке «Игры» и проверьте, что она работает нормально.");
                }
                else if (auto && gpu) x.Todo.Add("Для PhysX на видеокарте выключите «Находить начало и конец бенчмарка автоматически» и задайте «Записанный интервал» короче сцены. Этот запуск записал " + Sec(r.Seconds) + ".");
                else x.Todo.Add("Задайте «" + (r.AutoDetect ? "Самый долгий записываемый бенчмарк" : "Записанный интервал") + "» короче сцены. Этот запуск записал " + Sec(r.Seconds) + ".");
                explained = true;
            }

            if (!explained)
            {
                var frameStop = Regex.Match(note, "Захват кадров остановлен: ([^\\r\\n]+)");
                string mismatch = r.ProcessorMismatch();
                if (frameStop.Success)
                {
                    x.Title = "Запись остановилась на полпути";
                    x.Happened.Add("Панель потеряла данные кадров игры во время записи: «" + frameStop.Groups[1].Value.Trim() + "”");
                    x.Why.Add("Это происходит, когда игра неожиданно закрывается или перезапускается либо её данные кадров больше нельзя прочитать.");
                    x.Todo.Add("Запустите ещё раз. Если повторится, проверьте, что игра нормально работает при запуске кнопкой «Играть».");
                }
                else if (note.Contains("Не удалось подтвердить, что UnhobbleX+ был активен"))
                {
                    x.Title = "UnhobbleX+ не подтверждён для каждого кадра";
                    x.Happened.Add("Этот запуск запрашивал UnhobbleX+, но часть записанных кадров не подтвердила, что UnhobbleX+ был включён.");
                    x.Why.Add("Режим, вероятно, ещё переключался или был изменён во время запуска, поэтому результат может смешивать режимы.");
                    x.Todo.Add("Запустите ещё раз, не переключая режимы во время записи (F5 / F6 или живой мониторинг).");
                }
                else if (note.Contains("Записанный режим PhysX отличался"))
                {
                    x.Title = "Записан другой режим PhysX";
                    x.Happened.Add("Часть кадров отрисована в другом режиме PhysX, чем запрашивал запуск.");
                    x.Why.Add("Режим был переключён во время запуска (F5 / F6 или живой мониторинг) либо игра стартовала в другом режиме. Смешанные результаты нельзя сравнивать с другими запусками.");
                    x.Todo.Add("Запустите ещё раз, не переключая режимы во время записи.");
                }
                else if (mismatch != null && note.Contains(mismatch))
                {
                    x.Title = gpu && r.PhysXProcessor != "GPU" ? "Запрашивался PhysX на видеокарте, но его выполнил процессор" : "PhysX выполнила видеокарта вместо процессора";
                    x.Happened.Add(mismatch);
                    x.Why.Add("Панель управления NVIDIA решает, где работает PhysX игры — на видеокарте или на процессоре; UnhobbleX может ускорять только процессорный путь.");
                    x.Todo.Add("Откройте панель управления NVIDIA, выберите «Configure Surround, PhysX», задайте процессор PhysX и запустите бенчмарк ещё раз.");
                }
                else if (note.Contains("не подтвердил восстановление настроек"))
                {
                    x.Title = "Восстановление настроек не подтверждено";
                    x.Happened.Add("Сцена во время работы меняет некоторые настройки игры и потом возвращает их. В этот раз возврат не подтверждён.");
                    x.Why.Add("У игры могли остаться временные настройки сцены, например разрешение или графические параметры.");
                    x.Todo.Add("Проверьте настройки игры. В launcher.log запуска указана команда восстановления для этой сцены (ниже, если она есть).");
                    foreach (Match m in Regex.Matches(log, @"[^\r\n]*(?:[Rr]ecovery|RestoreOnly|restore by hand)[^\r\n]*")) x.Log.Add(m.Value.Trim());
                }
                else if (r.LauncherExitCode != 0)
                {
                    x.Title = "Сцена не смогла завершиться";
                    x.Happened.Add("Лаунчер сцены — он настраивает игру, запускает сцену и потом восстанавливает ваши настройки — сообщил об ошибке (код " + r.LauncherExitCode + ").");
                    x.Why.Add("Его собственные слова — ниже, из launcher.log запуска.");
                    x.Todo.Add("Запустите ещё раз. Если повторится, строки ниже подскажут, что исправить, а полный журнал лежит в папке запуска.");
                }
                else
                {
                    x.Title = r.Status;
                    var lines = note.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                    x.Happened.Add(lines.Count > 0 ? "Запуск сообщил: «" + lines[lines.Count - 1] + "”" : "Других подробностей у запуска нет.");
                    x.Todo.Add("Запустите ещё раз. Полный журнал запуска лежит в его папке (launcher.log).");
                }
            }

            // The launcher's own words: failures and errors, plus the game's own result when the scene printed one.
            if (log.Length > 0 && r.Status != "Неполные данные" && r.Status != "Остановлено досрочно")
            {
                var seen = new HashSet<string>(x.Log);
                foreach (var line in log.Split('\n').Select(l => l.Trim()))
                    if (line.Length > 0 && Regex.IsMatch(line, @"fail|error|could not|couldn't|exception|crash|refus|timed out|Average framerate", RegexOptions.IgnoreCase)
                        && !Regex.IsMatch(line, @"^Recovery if interrupted|^Backup:", RegexOptions.IgnoreCase) && seen.Add(line)) x.Log.Add(line);
                if (x.Log.Count > 10) x.Log.RemoveRange(0, x.Log.Count - 10);
            }
            return x;
        }
    }

    // The popup: what happened, why, what to do, and the log lines it is based on.
    static class RunExplanationDialog
    {
        public static void Show(IWin32Window owner, RunExplanation x, string folder) { using (var form = Build(x, folder)) form.ShowDialog(owner); }

        // Laid out in real pixels: fonts already render at the screen's DPI, so sizes and margins are scaled by the same factor here
        // (the form does no automatic scaling of its own).
        internal static Form Build(RunExplanation x, string folder)
        {
            float k = 1f; try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiX / 96f; } catch (Exception) { }
            Func<int, int> P = delegate(int n) { return (int)Math.Round(n * k); };
            Func<int, int, int, int, Padding> Pad = delegate(int l, int t, int r, int b) { return new Padding(P(l), P(t), P(r), P(b)); };
            int width = P(500);
            var form = new Form { Text = "Что произошло в этом запуске", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent, AutoScaleMode = AutoScaleMode.None, Font = new Font("Segoe UI", 9f), BackColor = Color.White };
            var body = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = Pad(18, 14, 18, 6) };
            Func<string, Font, Color, Padding, Label> add = delegate(string text, Font font, Color color, Padding margin) {
                var label = new Label { Text = text, Font = font, ForeColor = color, AutoSize = true, MaximumSize = new Size(width, 0), Margin = margin, UseMnemonic = false };
                body.Controls.Add(label); return label;
            };
            var heading = new Font("Segoe UI", 9f, FontStyle.Bold);
            add(x.Title, new Font("Segoe UI", 12f, FontStyle.Bold), Color.FromArgb(30, 36, 46), Pad(0, 0, 0, 10));
            Action<string, List<string>, bool> section = delegate(string title, List<string> lines, bool bullets) {
                if (lines.Count == 0) return;
                add(title, heading, Color.FromArgb(30, 36, 46), Pad(0, 4, 0, 3));
                foreach (var line in lines) add((bullets && lines.Count > 1 ? "• " : "") + line, form.Font, Color.FromArgb(40, 46, 56), Pad(0, 0, 0, 5));
            };
            section("Что произошло", x.Happened, false);
            section("Причина", x.Why, true);
            section("Что можно сделать", x.Todo, true);
            if (x.Log.Count > 0) {
                add("Из журнала запуска (launcher.log)", heading, Color.FromArgb(30, 36, 46), Pad(0, 6, 0, 3));
                add(string.Join("\n", x.Log.ToArray()), new Font("Consolas", 8.25f), Color.DimGray, Pad(0, 0, 0, 5));
            }
            var scroller = new Panel { AutoScroll = true, Dock = DockStyle.Fill };
            scroller.Controls.Add(body);
            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = Pad(12, 8, 12, 12), BackColor = Color.FromArgb(244, 246, 249) };
            var close = new Button { Text = "Закрыть", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(P(96), P(30)), Margin = Pad(8, 0, 0, 0) };
            buttons.Controls.Add(close); form.CancelButton = close; form.AcceptButton = close;
            if (folder != null && Directory.Exists(folder)) {
                var open = new Button { Text = "Открыть папку запуска", AutoSize = true, MinimumSize = new Size(P(120), P(30)), Margin = Pad(8, 0, 0, 0) };
                open.Click += delegate { try { System.Diagnostics.Process.Start("explorer.exe", "\"" + folder + "\""); } catch (Exception) { } };
                buttons.Controls.Add(open);
            }
            form.Controls.Add(scroller); form.Controls.Add(buttons);
            // Fit the text, up to two thirds of the screen; longer explanations scroll.
            var size = body.GetPreferredSize(Size.Empty);
            int maxHeight = Math.Max(P(240), Screen.PrimaryScreen.WorkingArea.Height * 2 / 3);
            form.ClientSize = new Size(Math.Max(size.Width, width + P(36)) + (size.Height > maxHeight ? SystemInformation.VerticalScrollBarWidth : 0),
                Math.Min(size.Height, maxHeight) + buttons.GetPreferredSize(Size.Empty).Height);
            form.ActiveControl = close;
            return form;
        }
    }
}
