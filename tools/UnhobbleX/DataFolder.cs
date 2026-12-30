using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace UnhobbleX
{
    // Everything UnhobbleX keeps for itself (panel settings, keyboard shortcuts, benchmark runs, test-scene backups) lives in
    // one folder next to UnhobbleX.exe, so deleting the UnhobbleX folder removes it all. Game folders are the exception: setup changes them,
    // and Remove on the Games page puts them back.
    // UNHOBBLEX_DATA overrides the location (development, tests). The panel publishes the folder it uses in that variable, so the scene and
    // benchmark scripts it starts write to the same place.
    static class DataFolder
    {
        internal const string Name = "UnhobbleX-data", Variable = "UNHOBBLEX_DATA";
        static string root;

        internal static string ExeFolder { get { return Path.GetDirectoryName(Path.GetFullPath(Assembly.GetExecutingAssembly().Location)); } }
        static string Override { get { string v = Environment.GetEnvironmentVariable(Variable); return !string.IsNullOrEmpty(v) && Path.IsPathRooted(v) ? Path.GetFullPath(v) : null; } }
        internal static string Root { get { return root ?? (root = Override ?? Path.Combine(ExeFolder, Name)); } }
        internal static string In(params string[] parts) { return Path.Combine(Root, Path.Combine(parts)); }
        // UNHOBBLEX_GAMES_READ_ONLY=1 (tests, tools/test_gate.py): the panel copies nothing into game folders by itself. A test panel with a scratch
        // data folder would otherwise give the real set-up games its scratch keys and own-effects switch, or delete theirs.
        internal static bool GamesReadOnly { get { return Environment.GetEnvironmentVariable("UNHOBBLEX_GAMES_READ_ONLY") == "1"; } }

        // Run from inside a ZIP, Windows and archivers unpack the exe into the temp folder, and everything saved there is lost later.
        internal static bool InTemp(string folder)
        {
            try {
                string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') + "\\";
                return (Path.GetFullPath(folder).TrimEnd('\\') + "\\").StartsWith(temp, StringComparison.OrdinalIgnoreCase);
            } catch (Exception) { return false; }
        }
        internal static bool CanWrite(string folder)
        {
            try {
                Directory.CreateDirectory(folder);
                string probe = Path.Combine(folder, ".unhobblex-write-test-" + Guid.NewGuid().ToString("N"));
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return true;
            } catch (Exception) { return false; }
        }

        // Called once when the panel starts (not for --demo previews). False: the user chose not to continue.
        internal static bool CheckAtStartup()
        {
            if (Override == null) {
                string exe = ExeFolder, problem = null; bool writable = CanWrite(Root);
                if (InTemp(exe))
                    problem = "UnhobbleX запущен из временной папки — вероятно, прямо из ZIP-архива.\n\n"
                        + "Сначала распакуйте ZIP в собственную папку (щёлкните правой кнопкой мыши > «Извлечь все»), затем запускайте UnhobbleX.exe оттуда. "
                        + "UnhobbleX нужна папка «" + AppFiles.Name + "», которая идёт в комплекте, а настройки и результаты бенчмарков он хранит в папке «" + Name + "» рядом с exe. Всё, что хранится во временной папке, позже будет потеряно.";
                else if (AppFiles.Root == null)
                    problem = "Рядом с UnhobbleX.exe отсутствует папка «" + AppFiles.Name + "»:\n" + exe + "\n\n"
                        + "В ней лежат загрузчик PhysX, тестовые сцены и мини-игра. Распакуйте весь ZIP заново, не разделяя UnhobbleX.exe и папку «"
                        + AppFiles.Name + "». Без неё панель не сможет настраивать игры.";
                else if (!writable)
                    problem = "UnhobbleX не может сохранять данные в своей папке:\n" + exe + "\n\n"
                        + "Он хранит настройки и результаты бенчмарков в папке «" + Name + "» рядом с exe. "
                        + "Переместите папку UnhobbleX туда, куда можно писать, например в «Документы» или в папку с играми, и запускайте оттуда.";
                if (problem != null) {
                    if (MessageBox.Show(problem + "\n\nПродолжить всё равно?", "UnhobbleX", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
                    if (!writable) root = Path.Combine(Path.GetTempPath(), Name);       // this session only; Windows clears it eventually
                }
            }
            Environment.SetEnvironmentVariable(Variable, Root);
            return true;
        }
    }

    // The files that come with UnhobbleX.exe: the PhysX loader, the test-scene scripts and the mini-game. The release ZIP ships them as
    // plain files in an UnhobbleX-files folder next to the exe, in the source tree's own layout (loader\, scripts\, tools\, playground\,
    // assets\), so a source checkout works the same way: a panel built in the repo (tools\UnhobbleX or dist) finds the repo root above it.
    // The panel never writes programs or scripts out of itself; it runs these files where they are (an elevated panel copies the scene
    // scripts to an administrators-only folder first, see SceneLauncher).
    static class AppFiles
    {
        internal const string Name = "UnhobbleX-files";
        static readonly object gate = new object();
        static string root; static bool searched;

        static bool Holds(string folder) { return File.Exists(Path.Combine(folder, @"scripts\FixPhysx_SceneLauncher.ps1")) && File.Exists(Path.Combine(folder, "SceneCatalog.json")); }
        // Null when neither the shipped folder nor a source checkout is found.
        internal static string Root {
            get {
                lock (gate) {
                    if (searched) return root;
                    searched = true;
                    try {
                        string here = DataFolder.ExeFolder, shipped = Path.Combine(here, Name);
                        if (Holds(shipped)) return root = shipped;
                        // tools\UnhobbleX\UnhobbleX.exe and dist\UnhobbleX.exe in a source checkout: the repo is at most two folders up.
                        string up = here;
                        for (int i = 0; i < 2 && up != null; i++) { up = Path.GetDirectoryName(up); if (up != null && File.Exists(Path.Combine(up, @"tools\UnhobbleX\build.bat")) && Holds(up)) return root = up; }
                    } catch (Exception) { }
                    return root = null;
                }
            }
        }
        // The full path of a file that comes with UnhobbleX, or an error the player can act on.
        internal static string Need(string relative)
        {
            string folder = Root;
            if (folder == null) throw new FileNotFoundException("Папка «" + Name + "» отсутствует рядом с UnhobbleX.exe. Распакуйте весь ZIP UnhobbleX заново, не разделяя UnhobbleX.exe и папку «" + Name + "».");
            string path = Path.Combine(folder, relative);
            if (!File.Exists(path)) throw new FileNotFoundException("Отсутствует файл, который идёт в комплекте UnhobbleX: " + Name + "\\" + relative + ". Распакуйте весь ZIP UnhobbleX заново.", path);
            return path;
        }
    }
}
