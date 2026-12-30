// Modes.cs - the panel's mode switch (Original PhysX / UnhobbleX / UnhobbleX+ / UnhobbleX Max; internally Off / Exact / Enhanced / ProMax): which of the modes the connected game offers right now, which one is in effect, what to say under the switch, and what a
// choice writes into the control block.  Pure logic, no controls (so scripts/mode_switch_test.cs runs it on any machine); UnhobbleX.cs paints it (ModeSwitch) and does the writing.
//
// Enhanced (UnhobbleX+): game-specific experimental effects and optimizations.  ProMax (UnhobbleX Max, games that have one): even more effects, plus gameplay
// effects and tools (flight, no-clip, maximum effect counts); stored as effects_promax (0x134) beside effects_mode, so a bridge that only knows effects_mode == 1 still sees Enhanced.
// Enhanced remains available for supported games across menu/loading transitions.
// Bridge readiness affects the status text, not the available choices.
//
// Gpu (NVIDIA GPU PhysX): NVIDIA's own path.  The core picks CPU or GPU once, when the game creates its PhysX SDK, from the NVIDIA Control Panel's PhysX processor, and the
// panel follows that setting: it does not switch processors (keeping a game on the CPU behind the setting's back lost the GPU-only effects the game had chosen).  On the GPU
// the switch shows only Gpu: UnhobbleX has no effect there and only shows and records performance; the CPU modes need the setting on CPU and a game restart.
// ParCtl.physx_processor (0x13C) says what the running game got.
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace UnhobbleX
{
    enum PhysMode { Off = 0, Exact = 1, Enhanced = 2, ProMax = 3, Gpu = 4 }

    static class GameId { public const int None = 0, Metro = 1, Borderlands2 = 2, Arkham = 3, MirrorsEdge = 4, Cryostasis = 5, Mafia2 = 6, ArkhamCity = 7, Alice = 8; }               // ParCtl.game (loader/par_ctl.h, PC_GAME_*)
    static class EffectsStatus { public const int Absent = 0, Ready = 1, Active = 2, Failed = 3; }              // ParCtl.effects_status (0xD0): the SDK bridge says what it is doing

    // ParCtl.physx_processor (0x13C, loader/par_ctl.h PC_PROC_*): bit 8 known, bits 0-1 what the SDK got (0 CPU, 1 GPU), bits 4-5 the request it was launched with.
    static class Processor
    {
        public const int Known = 0x100, Gpu = 1, RequestAuto = 0, RequestCpu = 1, RequestGpu = 2;
        public static bool IsKnown(int value) { return (value & Known) != 0; }
        public static bool OnGpu(int value) { return IsKnown(value) && (value & 3) == Gpu; }
        public static int Request(int value) { return (value >> 4) & 3; }
    }

    // Who simulates the game's particle effects: ParCtl.ownfx_* (0x158, loader/par_ctl.h), written by the unified core's host for Borderlands 2 and Metro: Last Light.
    // ours = UnhobbleX's; handed = with PhysX since the mode was left, back when it returns; outside = with PhysX until the game creates them again; always = kinds that
    // never leave PhysX.  The host only knows the effects created since it was switched on, so no count is never shown as "the game has none".
    static class OwnFx
    {
        public const int Armed = 1, Stopped = 2, Wanted = 4, Active = 8;
        public const int StepUnified = 4;                   // step chart flag of a step of the unified core (1 parallel, 2 too small, 3 hook off are PhysX's: par_ctl.h PC_FLAG_*)
        // The newest steps of PhysX's ring (hist: ms, flag) and of the unified core's (own: ms, how many PhysX steps there had been when it landed), oldest first in the
        // order they happened, at most max.  xTotal: steps ever written, xSize: the ring's length in entries, xN: how many of its newest may be read.  Nothing older
        // than a step a ring has lost is given: its place among the other ring's steps is unknown.  The loader's ovl_merge_steps (par_overlay.c), which the overlay uses.
        public static int MergeSteps(byte[] hist, uint histTotal, int histSize, int histN, byte[] own, uint ownTotal, int ownSize, int ownN, int max, out float[] ms, out int[] fl)
        {
            int np = hist != null && histSize > 0 && histN > 0 ? histN : 0, nu = own != null && ownSize > 0 && ownN > 0 ? ownN : 0, n = Math.Max(0, Math.Min(np + nu, max)), ip = 0, iu = 0, k;
            bool lostP = hist != null && histSize > 0 && histTotal != (uint)np, lostU = own != null && ownSize > 0 && ownTotal != (uint)nu;
            var m = new float[n]; var f = new int[n];
            for (k = n - 1; k >= 0; k--)
            {
                uint p = unchecked(histTotal - 1u - (uint)ip); int uo = iu < nu ? (int)(unchecked(ownTotal - 1u - (uint)iu) % (uint)ownSize) * 8 : -1;
                if (uo >= 0 && (unchecked((int)(BitConverter.ToUInt32(own, uo + 4) - p)) > 0 || (ip >= np && !lostP))) { m[k] = BitConverter.ToSingle(own, uo); f[k] = StepUnified; iu++; }
                else if (ip < np && (iu < nu || !lostU)) { int o = (int)(p % (uint)histSize) * 8; m[k] = BitConverter.ToSingle(hist, o); f[k] = BitConverter.ToInt32(hist, o + 4) & 3; ip++; }
                else break;
            }
            int cut = k + 1; n -= cut; ms = new float[n]; fl = new int[n]; Array.Copy(m, cut, ms, 0, n); Array.Copy(f, cut, fl, 0, n);
            return n;
        }
        public enum Tone { Plain, Good, Warn, Bad }
        static string Count(int effects, int particles) { return effects + (effects == 1 ? " эффект, " : " эффектов, ") + particles + (particles == 1 ? " частица" : " частиц"); }
        // null: nothing to show (a game without the unified core, or a loader from before these fields).  modeOn: UnhobbleX+ or Max is selected.
        public static string Line(int schema, int state, int ours, int oursParticles, int handed, int handedParticles, int outside, int outsideParticles, int always, int moving, bool modeOn, out Tone tone)
        {
            tone = Tone.Plain;
            if (schema != 1) return null;
            if ((state & Stopped) != 0) { tone = Tone.Bad; return "Эффекты: PhysX · единое ядро остановилось после ошибки (см. physx_loader.log)"; }
            if ((state & Armed) == 0) return "Эффекты: PhysX · единое ядро выключено";
            bool wanted = (state & Wanted) != 0;
            int physx = handed + outside;
            string tail = (moving > 0 ? " · переключаемся" : "") + (always > 0 ? " · " + always + " ещё всегда используют PhysX" : "");
            if (physx == 0)
            {
                if (ours > 0) { tone = moving > 0 ? Tone.Plain : Tone.Good; return "Эффекты: единое ядро · " + Count(ours, oursParticles) + tail; }
                if (!wanted) return "Эффекты: PhysX · единое ядро выключено" + tail;
                if (!modeOn) return "Эффекты: PhysX · выберите UnhobbleX+, чтобы запустить единое ядро" + tail;
                return "Эффекты: единое ядро включено, своих ещё нет · оно выполняет эффекты, которые игра создаст с этого момента" + tail;
            }
            string head = ours > 0 ? "Эффекты: единое ядро " + Count(ours, oursParticles) + " · PhysX " + Count(physx, handedParticles + outsideParticles)
                                   : "Эффекты: PhysX · " + Count(physx, handedParticles + outsideParticles);
            const string stays = "созданы в другом режиме или при выключенном едином ядре: PhysX сохранит их, пока игра не создаст их заново, обычно на следующем уровне";
            string why;
            if (!wanted) why = "единое ядро выключено";
            else if (outside > 0) { if (modeOn) tone = Tone.Warn; why = (handed > 0 || ours > 0 ? outside + " " : "") + stays; }
            else why = modeOn ? "возврат к единому ядру" : "они вернутся в единое ядро в UnhobbleX+";
            return head + " · " + why + tail;
        }
    }

    // Which games can run GPU PhysX on a card with the NVIDIA setting on GPU.  Older cards (RTX 40 and before) run it for every game.  RTX 50 (Blackwell) cards have no 32-bit CUDA, so NVIDIA's
    // driver 591.44 (December 2025) added it back game by game: of ours Arkham City, Borderlands 2, Mafia II, Metro 2033, Metro: Last Light and Mirror's Edge.  Arkham Asylum was announced for
    // early 2026 (not confirmed here), Cryostasis and the Mafia II Public Demo are not on the list; the loader's report of what the game really got (Processor) always decides in the end.
    // Ids are the scene catalog's Game values.
    static class GpuPhysXSupport
    {
        static readonly string[] BlackwellListed = { "ArkhamCity", "BL2", "Mafia2", "Metro2033", "MetroLL", "ME" };
        public static bool IsBlackwell(string gpuName) { return gpuName != null && Regex.IsMatch(gpuName, @"RTX\s*50[0-9]0"); }
        // Whether the setting can put this game on the GPU: always off Blackwell, and on it only for the listed games.  An unknown card name (null) counts as able.
        public static bool CanRun(string gpuName, string game) { return !IsBlackwell(gpuName) || Array.IndexOf(BlackwellListed, game) >= 0; }
    }

    sealed class ModeChoice
    {
        public readonly PhysMode Mode; public readonly string Label, ShortLabel, Caption, Tip;
        public ModeChoice(PhysMode mode, string label, string shortLabel, string caption, string tip) { Mode = mode; Label = label; ShortLabel = shortLabel; Caption = caption; Tip = tip; }
    }

    // What the SDK bridge reports about the enhanced effects besides its status (ParCtl 0xD4 .. 0x110): read only while the bridge is active.
    sealed class EffectsTelemetry
    {
        public int Backend, ActiveCaps, PerfFlags, SpriteModules, GooLods, BatchEmitters, ParameterWrites;
        public float Multiplier, ControllerMs, ApplyMs, SmoothedFrameMs;

        static float Fin(float v) { return float.IsNaN(v) || float.IsInfinity(v) ? 0f : v; }       // the block is written by another process: no NaN in the text

        public string Describe()
        {
            string backend = Backend == 1 ? "CPU" : Backend == 2 ? "GPU" : Backend == 3 ? "гибридный" : "неизвестно";
            string physx = (ActiveCaps & 8) != 0 ? "Перехват PhysX на процессоре включён" : "Перехват PhysX на процессоре недоступен";
            float frameMs = Fin(SmoothedFrameMs);
            string frame = frameMs > 0 ? string.Format("{0:0.0} мс — сглаженное время кадра", frameMs) : "время кадра ещё не измерено";
            string gpu = (PerfFlags & 6) == 0 ? "замеры вычислений/рендера видеокарты недоступны" : "замеры видеокарты активны";
            return string.Format("UnhobbleX Max активен · {0} эффектов · {1}\n{2} спрайтовых модулей / {3} уровней детализации слизи · {4:0.0}× · {5}\nМост {6:0.00} мс/тик · применение {7:0.00} мс · последняя партия: {8} излучателей / {9} записей · {10}.",
                backend, physx, SpriteModules, GooLods, Fin(Multiplier), frame, Fin(ControllerMs), Fin(ApplyMs), BatchEmitters, ParameterWrites, gpu);
        }
    }

    sealed class ModeView
    {
        public bool Usable;                          // a choice can be made now
        public PhysMode Selected = PhysMode.Off;     // the mode in effect (meaningful when Usable)
        public readonly List<ModeChoice> Choices = new List<ModeChoice>();   // what this game offers now, in this order; never a mode that cannot work
        public string Placeholder = "";              // shown in place of the choices while !Usable
        public string Note = "";                     // under the switch: what the selected mode does, why something is not offered
        public bool Warn;                            // the note reports a problem
        public bool OnGpu;                           // the connected game runs NVIDIA GPU PhysX (its SDK said so)
        public bool RestartPending;                  // the game is on the GPU but the NVIDIA setting now says CPU: it applies at the next launch

        public int IndexOf(PhysMode m) { for (int i = 0; i < Choices.Count; i++) if (Choices[i].Mode == m) return i; return -1; }
        public bool Offers(PhysMode m) { return IndexOf(m) >= 0; }

        public PhysMode Step(int direction)
        {
            int index = IndexOf(Selected);
            if (!Usable || index < 0) return Selected;
            index = Math.Max(0, Math.Min(Choices.Count - 1, index + Math.Sign(direction)));
            return Choices[index].Mode;
        }

        // Availability is a game capability; readiness can change during level travel.
        public static bool OffersEnhanced(int game, int effectsStatus) { return (game == GameId.Borderlands2 || game == GameId.MirrorsEdge || ((game == GameId.Mafia2 || game == GameId.Metro || game == GameId.Arkham || game == GameId.ArkhamCity || game == GameId.Cryostasis || game == GameId.Alice) && (effectsStatus == EffectsStatus.Ready || effectsStatus == EffectsStatus.Active))); }

        // Games with a Pro Max step above Enhanced (loader/par_ctl.h par_ctl_offers_promax).
        public static bool OffersProMax(int game) { return game == GameId.MirrorsEdge || game == GameId.Borderlands2; }

        // Borderlands 2's Adaptive 60 FPS request (ParCtl.bl2_adaptive_mode) that choosing m sets first: on for Enhanced, off for Pro Max; -1 = leave it.  The checkbox can change it afterwards in both.
        public static int AdaptiveDefault(int game, PhysMode m) { return game != GameId.Borderlands2 ? -1 : m == PhysMode.Enhanced ? 1 : m == PhysMode.ProMax ? 0 : -1; }

        // The control block values a choice stands for.
        public static void Request(PhysMode m, out int enabled, out int effectsMode) { int promax; Request(m, out enabled, out effectsMode, out promax); }
        public static void Request(PhysMode m, out int enabled, out int effectsMode, out int promax)
        {
            enabled = m == PhysMode.Off || m == PhysMode.Gpu ? 0 : 1;
            effectsMode = m == PhysMode.Enhanced || m == PhysMode.ProMax ? 1 : 0;
            promax = m == PhysMode.ProMax ? 1 : 0;
        }

        // The writes a choice makes, in order, as (offset, value) pairs.  The SDK bridge acts on "enabled and effects_mode == 1" and, when there is no such request, clears effects_mode itself.  So a request
        // is made with enabled already set (Enhanced writes enabled first) and withdrawn with effects_mode first: the pair never reads (enabled 0, effects_mode 1) halfway, which the bridge would undo.
        // Pro Max is set last and withdrawn first, so a weaker request never reads as Pro Max on the way.
        public static KeyValuePair<int, int>[] Writes(PhysMode m, int enabledOffset, int effectsModeOffset, int promaxOffset)
        {
            int enabled, effects, promax; Request(m, out enabled, out effects, out promax);
            var en = new KeyValuePair<int, int>(enabledOffset, enabled);
            var fx = new KeyValuePair<int, int>(effectsModeOffset, effects);
            var pm = new KeyValuePair<int, int>(promaxOffset, promax);
            return m == PhysMode.ProMax ? new[] { en, fx, pm } : m == PhysMode.Enhanced ? new[] { pm, en, fx } : new[] { pm, fx, en };
        }

        const string OriginalDescription = "Штатный PhysX (один поток). Работает исходный, неизменённый физический движок.";
        const string ExactDescription = "Многопоточный PhysX на процессоре со штатными эффектами. Физика даёт те же результаты, что и оригинал, везде, где это проверялось.";
        const string MaxFlight = "Удерживайте настроенную клавишу подъёма, чтобы взлететь в полёте без столкновений. Управление полётом — в «Дополнительные настройки» > «Клавиши».";
        const string MirrorsEdgeMaxDescription = "UnhobbleX Max (Mirror's Edge): дополнительное стекло при таранах дверей и взлётах, плюс стекло, бетон и искры при ударах. Удерживайте левую кнопку мыши, чтобы продолжать удары. Выбор другого режима приземляет вас и возвращает столкновения. " + MaxFlight;

        static ModeChoice OffChoice() { return new ModeChoice(PhysMode.Off, "1 · Исходный PhysX", "1 · Исходный", "собственный у игры", OriginalDescription); }
        static ModeChoice ExactChoice() { return new ModeChoice(PhysMode.Exact, "2 · UnhobbleX", "2 · UnhobbleX", "Многопоточный PhysX на процессоре", ExactDescription); }
        static ModeChoice EnhancedChoice(int game)
        {
            string detail = game == GameId.ArkhamCity ? "Оптимизирует физику плотного дыма и ткани для более высокого FPS. Движение плаща и плотность дыма могут слегка отличаться в напряжённом бою."
                : game == GameId.Arkham ? "Сокращает проходы решателя ткани ради экономии времени процессора. Плащи могут выглядеть чуть мягче или рваться иначе."
                : game == GameId.Mafia2 ? "Оптимизирует ткань пальто и усыпляет осевшие обломки до следующего воздействия, освобождая время процессора при перестрелках."
                : game == GameId.Metro ? "Усыпляет осевшие частицы жидкости и обломков до следующего воздействия, снижая нагрузку на процессор в затяжном бою."
                : game == GameId.Cryostasis ? "Упрощает взаимодействия частиц жидкости и отсекает старые капли при большой нагрузке ради более плавной воды."
                : game == GameId.Alice ? "Снимает ограничение игры в 30 FPS, до 144 FPS. С включённым «Экспериментально: единое физическое ядро» чёрная слизь также работает на собственной жидкостной симуляции UnhobbleX, которая стоит лишь малую часть от PhysX. Движение слизи может слегка отличаться."
                : game == GameId.MirrorsEdge ? "Переводит стандартные столкновения частиц и стекла в несколько потоков. Переключитесь на UnhobbleX Max ради дополнительных боевых обломков и полёта."
                : "Сохраняет штатное число частиц, работая на более лёгкой жидкостной симуляции для кислоты и шлака. При большой нагрузке снижает детализацию жидкости, чтобы удержать частоту кадров.";
            return new ModeChoice(PhysMode.Enhanced, "3 · UnhobbleX+", "3 · UnhobbleX+", "Экспериментально", "UnhobbleX+ (экспериментально). " + detail);
        }

        static ModeChoice GpuChoice() { return new ModeChoice(PhysMode.Gpu, "PhysX: видеокарта", "PhysX на видеокарте", "на вашей видеокарте", "PhysX работает на вашей видеокарте (задано в панели управления NVIDIA). " + GpuNoEffect); }

        // What the GPU view says (Live monitor note, Test scenes, Benchmarks): UnhobbleX does nothing on GPU PhysX.
        public const string GpuNoEffect = "Здесь UnhobbleX только показывает и записывает производительность. Чтобы ускорить PhysX через UnhobbleX, установите процессор PhysX на «Процессор» в панели управления NVIDIA и перезапустите игру.";

        static ModeChoice ProMaxChoice(int game)
        {
            string detail = game == GameId.Borderlands2
                ? "UnhobbleX Max (Borderlands 2): максимальное число частиц по умолчанию, адаптивная детализация выключена, плюс бесконечные боеприпасы и гранаты. Другие режимы возвращают обычный расход боеприпасов и движение. " + MaxFlight
                : MirrorsEdgeMaxDescription;
            return new ModeChoice(PhysMode.ProMax, "4 · UnhobbleX Max", "4 · Max", "эффекты + инструменты", detail);
        }

        // connected: a game (or the demo) is connected.  hookOk .. effectsStatus: ParCtl.hook_ok, game, enabled, effects_mode, effects_status.  tele: ParCtl 0xD4 .. 0x110, or null.  effectsPromax: ParCtl.effects_promax.
        // processor: ParCtl.physx_processor.  gpuSetting: the NVIDIA Control Panel's PhysX processor is a graphics card (null: no NVIDIA driver).  fileRequest: the game's
        // physx_processor.txt (no longer used: kept for callers).  gpuName: the card the NVIDIA setting names, for the note.
        public static ModeView From(bool connected, bool hookOk, int game, int enabled, int effectsMode, int effectsStatus, EffectsTelemetry tele, int effectsPromax = 0,
                                    int processor = 0, bool? gpuSetting = null, int fileRequest = -1, string gpuName = null)
        {
            var v = new ModeView();
            if (!connected)
            {
                v.Placeholder = "Ожидание игры";
                v.Note = "Настройте в «Игры / установка», затем запустите игру. Подключение произойдёт автоматически.";
                return v;
            }
            if (!hookOk && !Processor.OnGpu(processor))         // (on the GPU the game runs NVIDIA's current core, which the CPU hook need not know)
            {
                v.Placeholder = "Перехват PhysX не активен";
                v.Note = "Ждём ядро PhysX игры. Если это продолжается, проверьте physx_loader.log на предмет неподдерживаемой сборки или ошибки настройки.";
                return v;
            }
            v.Usable = true;
            v.OnGpu = Processor.OnGpu(processor);
            string card = string.IsNullOrEmpty(gpuName) ? "" : " (" + gpuName + ")";
            if (v.OnGpu)
            {
                v.Choices.Add(GpuChoice());
                v.Selected = PhysMode.Gpu;
                v.RestartPending = gpuSetting == false;
                v.Note = "PhysX работает на вашей видеокарте" + card + ".\n"
                       + (v.RestartPending ? "Настройка NVIDIA теперь указывает на процессор: перезапустите игру, чтобы использовать UnhobbleX. До этого UnhobbleX только показывает и записывает производительность." : GpuNoEffect);
                return v;
            }
            bool offered = OffersEnhanced(game, effectsStatus);
            v.Choices.Add(OffChoice()); v.Choices.Add(ExactChoice());
            bool proMax = offered && OffersProMax(game);
            if (offered) v.Choices.Add(EnhancedChoice(game));
            if (proMax) v.Choices.Add(ProMaxChoice(game));
            v.Selected = enabled == 0 ? PhysMode.Off : (effectsMode == 1 && offered ? (effectsPromax == 1 && proMax ? PhysMode.ProMax : PhysMode.Enhanced) : PhysMode.Exact);

            string extra = "";
            if (game == GameId.Borderlands2 && effectsStatus != EffectsStatus.Ready && effectsStatus != EffectsStatus.Active)
            {
                if (effectsStatus == EffectsStatus.Failed) { extra = "Эффекты UnhobbleX+ остановились с ошибкой, и вернулись исходные эффекты. Перезапустите игру, чтобы попробовать снова."; v.Warn = true; }
                else extra = "Эффекты UnhobbleX+ запускаются, когда вы окажетесь на уровне. Если этого не происходит, возможно, эта сборка BL2 не поддерживается: см. physx_loader.log.";
            }
            if (game == GameId.MirrorsEdge && v.Selected == PhysMode.ProMax && effectsStatus != EffectsStatus.Ready && effectsStatus != EffectsStatus.Active)
            {
                if (effectsStatus == EffectsStatus.Failed) { extra = "Экспериментальный мост стекла остановился с ошибкой. Перезапустите предпросмотр, чтобы повторить."; v.Warn = true; }
                else extra = "Если мост стеклянных действий остаётся недоступен на уровне, используйте «Обновить» на странице «Игры / установка» и перезапустите Mirror's Edge.";
            }
            switch (v.Selected)
            {
                case PhysMode.Off:
                    v.Note = OriginalDescription;
                    break;
                case PhysMode.Exact:
                    v.Note = ExactDescription;
                    break;
                default:
                    v.Note = game == GameId.ArkhamCity
                        ? string.Format(CultureInfo.InvariantCulture, "UnhobbleX+ (экспериментально): упрощает взаимодействия плотного дыма и снижает частоту обновления ткани, когда позволяет частота кадров. Бюджет решателя ткани: {0:0}%. Движение дыма и ткани, а также игровой процесс, зависящий от физики, могут измениться.\n{1}", (tele != null ? tele.Multiplier : .7f)*100, effectsStatus == EffectsStatus.Active ? "Ткань активна. Авторские итерации восстанавливаются после каждого шага." : "Ожидание следующего шага ткани.")
                        : game == GameId.Arkham
                        ? string.Format(CultureInfo.InvariantCulture, "UnhobbleX+ адаптивная ткань: бюджет итераций {0:0}%, цель 60 FPS. Родные контакты, крепления и ритм обновления сохранены.\n{1}", (tele != null ? tele.Multiplier : .7f)*100, effectsStatus == EffectsStatus.Active ? "Активна; авторские итерации восстанавливаются после каждого шага." : "Ожидание следующего шага ткани.")
                        : game == GameId.Mafia2
                        ? string.Format(CultureInfo.InvariantCulture, "UnhobbleX+ адаптивная ткань и осевшие обломки: целевой бюджет ткани {0:0}%, цель 60 FPS. Покоящиеся обломки усыпляют работу столкновений; родная опора перепроверяется каждые 0,1 с.\n{1}", (tele != null ? tele.Multiplier : .7f)*100, effectsStatus == EffectsStatus.Active ? "Активна; авторские итерации восстанавливаются после каждого шага." : "Ожидание следующего шага ткани.")
                        : game == GameId.MirrorsEdge
                        ? (v.Selected == PhysMode.ProMax
                            ? (effectsStatus == EffectsStatus.Active ? MirrorsEdgeMaxDescription : "UnhobbleX Max: ожидание моста стеклянных действий.")
                            : "UnhobbleX+: многопоточный PhysX на процессоре со штатными эффектами и бюджетами частиц. UnhobbleX Max включает дополнительные боевые эффекты.")
                        : game == GameId.Cryostasis
                        ? "UnhobbleX+ (экспериментально): вода пропускает самых дальних SPH-соседей. Движение воды может слегка отличаться."
                        : game == GameId.Alice
                        ? "UnhobbleX+ (экспериментально): снимает ограничение игры в 30 FPS, до 144 FPS. С включённым единым ядром чёрная слизь также работает на собственной жидкостной симуляции UnhobbleX. Лепестки, искры и обломки остаются на PhysX."
                        : game == GameId.Metro
                        ? "UnhobbleX+: осевшие частицы жидкости пропускают повторяющиеся столкновения с сетками при регулярных проверках опоры. Движущиеся и потревоженные частицы возвращаются к обычным столкновениям."
                        : game == GameId.Borderlands2 && v.Selected == PhysMode.Enhanced
                        ? (effectsStatus == EffectsStatus.Active
                            ? "UnhobbleX+: исходные бюджеты частиц с оптимизированной физикой слизи." +
                                (tele == null ? "" : string.Format(CultureInfo.CurrentCulture, "\nМост {0:0.00} мс/тик.", tele.ControllerMs))
                            : "UnhobbleX+: ожидание моста оптимизированной физики слизи.")
                        : effectsStatus == EffectsStatus.Active
                        ? (tele != null ? tele.Describe() : "Активны максимальное число частиц и упрощённая физика слизи.")
                        : "Ожидание, пока игра применит максимальное число частиц и упрощённую физику слизи.";
                    break;
            }
            if (game == GameId.Borderlands2 && v.Selected == PhysMode.ProMax) v.Note = "UnhobbleX Max: бесконечные боеприпасы и гранаты. " + MaxFlight + "\n" + v.Note;
            if (v.Selected < PhysMode.Enhanced && game == GameId.Borderlands2 && effectsStatus == EffectsStatus.Active) v.Note += "\nВосстанавливаем исходные эффекты…";   // the bridge has been asked to, and has not finished
            if (extra.Length > 0) v.Note += "\n" + extra;
            if (gpuSetting == true && Processor.IsKnown(processor))
                v.Note += GpuPhysXSupport.IsBlackwell(gpuName)
                    ? "\nПримечание: видеокарты серии RTX 50 поддерживают PhysX на видеокарте только в отдельных играх. Игры вне списка NVIDIA запускают PhysX на процессоре, поэтому здесь UnhobbleX работает."
                    : "\nНастройка NVIDIA запрашивает PhysX на видеокарте" + card + ", но эта игра создала свой PhysX на процессоре (собственная настройка PhysX в игре или настройка изменилась после запуска игры: перезапуск тогда переведёт её на видеокарту, где UnhobbleX не действует).";
            return v;
        }

        // True when `now` differs from `before` only in the numbers in it (with every number written as '#' the two texts are the same): the figures the bridge keeps updating.  The panel then shows the
        // new text at most once a second (the digits would blur, and the label would repaint at every refresh); any other change, a word, a line, is shown at once.
        static readonly Regex Number = new Regex("[0-9]+([.,][0-9]+)?", RegexOptions.CultureInvariant);
        public static bool OnlyNumbersChanged(string before, string now)
        {
            if (before == null || now == null || before == now) return false;
            return Number.Replace(before, "#") == Number.Replace(now, "#");
        }

        // Same switch (what it draws), whatever the note says: the control repaints only when this is false.
        public bool SameSwitch(ModeView o)
        {
            if (o == null || Usable != o.Usable || Selected != o.Selected || Choices.Count != o.Choices.Count || Placeholder != o.Placeholder) return false;
            for (int i = 0; i < Choices.Count; i++) if (Choices[i].Mode != o.Choices[i].Mode || Choices[i].Tip != o.Choices[i].Tip) return false;   // the tip names the game's effects
            return true;
        }
    }
}
