// Сборки в окне лаунчера: список, переключение, копия, «Поделиться» и файл друга.
// Вид лежит в BuildsView.cs, работа с файлами в Builds.cs и Share.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace OpenLauncher
{
    public sealed partial class MainView
    {
        private const long SpareSpace = 200000000;

        /// <summary>Окно новой сборки и нового названия. Проверки подставляют готовый ответ.</summary>
        public Func<BuildQuestion, bool> AskBuild;
        /// <summary>Что положить в файл. Проверки подставляют готовый ответ.</summary>
        public Func<SharePlan, string, bool> AskShare;
        /// <summary>Куда сохранить файл или какой открыть. Получает предложенное имя, для открытия null. Возвращает null, если игрок передумал.</summary>
        public Func<string, string> AskSharePath;

        private BuildsView builds;
        private int buildsShown;

        private void WireBuilds()
        {
            AskBuild = q => BuildWindow.Ask(q, Window);
            AskShare = (plan, name) => ShareWindow.Ask(plan, name, Window);
            AskSharePath = AskPath;
            builds = new BuildsView();
            Get<Border>("BuildsPlace").Child = builds.View;
            builds.RowPressed += async (what, row) =>
            {
                if (what == "select") await SelectBuildAsync(row);
                else if (what == "rename") RenameBuild(row.Build);
                else if (what == "remove") RemoveBuild(row);
                else OpenBuildFolder(row);
            };
            builds.Pressed += async what =>
            {
                if (what == "Create") await CreateBuildAsync(null);
                else if (what == "AddFolder") BrowseFolder();
                else if (what == "ShareBuild") await ShareBuildAsync();
                else await ImportBuildAsync();
            };
        }

        // ---------- Список ----------

        /// <summary>Показывает сборки. Папки ищутся в фоне: уснувший диск отвечает по несколько секунд.</summary>
        private async void ShowBuilds()
        {
            if (!Window.IsLoaded) return; // до открытия окна ждать в фоне нельзя: ответ пришёл бы не в его поток
            var number = ++buildsShown;
            var current = project;
            var game = GameFolder;
            var searching = found == null;
            List<BuildRow> rows;
            try
            {
                rows = await Task.Run(() => Builds.List(folder, current, game).Select(b => new BuildRow { Build = b, Path = b.Find(folder), Current = Builds.IsAt(b, game, folder), Size = b.Id != null && !b.Active ? Swap.SizeOf(folder, b.Id) : 0 }).ToList());
            }
            catch (Exception e)
            {
                rows = new List<BuildRow>();
                if (!discarded) Fail(L.T("Не удалось прочитать список сборок: {0}.", Reason(e)));
            }
            if (number != buildsShown || discarded) return; // список уже показывают заново
            builds.Show(rows, searching ? L.T("Ищу игру...") : L.T("Сначала нужна игра: скачайте её или укажите папку в разделе «Файлы игры»."), switching, game != null);
            var chosen = rows.Count > 1 ? rows.FirstOrDefault(r => r.Current) : null;
            var note = Get<TextBlock>("ChosenBuild");
            note.Visibility = chosen == null ? Visibility.Collapsed : Visibility.Visible;
            if (chosen != null) { note.Text = L.T("Сборка: {0}", chosen.Name); note.ToolTip = chosen.Path; }
            var inMenu = Get<TextBlock>("MenuBuild");
            inMenu.Visibility = note.Visibility;
            inMenu.Text = note.Text;
            buildName = chosen == null ? "" : chosen.Name;
            if (mods != null) mods.Build = buildName;
            ShowNick();
        }

        /// <summary>Записывает в список прежнюю и новую папку, чтобы обе остались под рукой.</summary>
        private void KeepBuilds(Project current, string before, string now, string name)
        {
            try
            {
                var list = Builds.List(folder, current, before);
                if (!list.Any(b => Builds.IsIn(b, now, folder)))
                    list.Add(new GameBuild { Project = current.Id, Name = Builds.FreeName(list, name ?? (list.Count == 0 ? L.T("Основная") : L.T("Сборка"))), Folder = Portable.ToSaved(now, folder) });
                Builds.Save(folder, current, list);
            }
            catch (Exception e) { Fail(L.T("Не удалось сохранить список сборок: {0}.", Reason(e))); }
        }

        /// <summary>Можно ли сейчас менять файлы и сборки. Если нет, говорит почему.</summary>
        private bool CanWork()
        {
            if (switching) { Say(L.T("Подождите, меняются файлы игры.")); return false; }
            if (mods != null && mods.Working) { Say(L.T("Подождите, в разделе «Моды» ещё идёт установка.")); return false; }
            if (Swap.IsPending(folder)) { Fail(L.T("Прошлое переключение сборки ещё не закончено. Закройте игру и откройте лаунчер снова, он доведёт его до конца.")); return false; }
            return !WithoutScriptsNow();
        }

        private async Task SelectBuildAsync(BuildRow row)
        {
            if (row.Current || !CanWork()) return;
            var game = await Task.Run(() => row.Build.Find(folder));
            if (game == null) { Say(L.T("Папка этой сборки не найдена. Если она на другом диске, подключите его.")); ShowBuilds(); return; }
            if (!CanWork()) return;
            if (row.Build.Id != null && !row.Build.Active) { await SwitchBuildAsync(row, game); return; }
            KeepBuilds(project, GameFolder, game, null);
            settings.GameFolders[project.Id] = row.Build.Folder;
            Save();
            Say(L.T("Выбрана сборка «{0}».", row.Name) + (Launch.IsGameRunning() ? " " + L.T("Запущенная сейчас игра остаётся прежней.") : ""));
            await BuildChangedAsync();
        }

        /// <summary>Папка игры сменилась: всё, что показывало прежнюю, обновляется.</summary>
        private async Task BuildChangedAsync()
        {
            var current = project;
            updateBar.Visibility = Visibility.Collapsed;
            filesState.Text = NotChecked;
            FindFolder(true);
            await FolderReadyAsync();
            var game = GameFolder;
            if (current != project || game == null) return;
            // «Новая графика» это и файлы, и параметр запуска. У каждой сборки файлы свои.
            var changes = graphicsChanges;
            var graphics = await Task.Run(() =>
            {
                try { var saved = FileList.SavedPath(folder, current); return File.Exists(saved) ? Graphics.Installed(Graphics.Parse(File.ReadAllText(saved)), game) : null; }
                catch (Exception) { return null; } // список испорчен, его обновит проверка файлов
            });
            if (current != project || game != GameFolder) return;
            if (graphics != null && !switching && changes == graphicsChanges) ShowGraphics(graphics == Graphics.New);
            if (settings.CheckUpdates) await CheckFilesAsync(false);
        }

        private void RenameBuild(GameBuild build)
        {
            if (switching) { Say(L.T("Подождите, меняются файлы игры.")); return; }
            try
            {
                var list = Builds.List(folder, project, GameFolder);
                var old = list.FirstOrDefault(b => b.Is(build));
                if (old == null) { ShowBuilds(); return; }
                var q = new BuildQuestion { Heading = L.T("Новое название"), Button = L.T("Сохранить"), Others = list, Old = old, Name = old.Name };
                if (!AskBuild(q)) return;
                old.Name = q.Name;
                Builds.Save(folder, project, list);
                Say(L.T("Сборка теперь называется «{0}».", q.Name));
            }
            catch (Exception e) { Fail(L.T("Не удалось сохранить список сборок: {0}.", Reason(e))); }
            ShowBuilds();
        }

        /// <summary>Убирает только строку. Файлы игры лаунчер не удаляет: в них скрипты и настройки игрока.</summary>
        private void RemoveBuild(BuildRow row)
        {
            if (row.Current || switching) return;
            if (row.Build.Id != null && row.Build.Active) { Say(L.T("Эта сборка сейчас стоит в игре. Сначала выберите в той же игре другую.")); return; }
            if (!AskView.Ask(Window, Window.Resources, L.T("Убрать сборку «{0}» из списка?", row.Name) + "\n\n" + L.T("Файлы останутся в папке {0}. Если они не нужны, удалите эту папку сами.", StoreOf(row)), false)) return;
            try
            {
                Builds.Save(folder, project, Builds.List(folder, project, GameFolder).Where(b => !b.Is(row.Build)).ToList());
                Say(L.T("Сборка «{0}» убрана из списка, файлы на месте.", row.Name));
            }
            catch (Exception e) { Fail(L.T("Не удалось сохранить список сборок: {0}.", Reason(e))); }
            ShowBuilds();
        }

        /// <summary>Где лежат файлы сборки: своя папка игры или папка с отличиями.</summary>
        private string StoreOf(BuildRow row)
        {
            if (row.Build.Id == null || row.Build.Active) return row.Path ?? row.Build.Folder;
            var files = Swap.FilesOf(folder, row.Build.Id);
            return Directory.Exists(files) ? files : Swap.Home(folder, row.Build.Id);
        }

        private void OpenBuildFolder(BuildRow row)
        {
            try { using (System.Diagnostics.Process.Start("explorer.exe", "\"" + StoreOf(row) + "\"")) { } }
            catch (Exception e) { Fail(L.T("Не удалось открыть папку: {0}", e.Message)); }
        }

        // ---------- Лёгкие сборки ----------

        /// <summary>Сверяет игру со списком и решает, какие файлы поменять местами. В игре ничего не меняет.</summary>
        private async Task<SwapPlan> PrepareSwapAsync(Project current, string game, GameBuild from, GameBuild to)
        {
            Say(L.T("Получаю список файлов..."));
            var list = await FileList.LoadAsync(current.FilesUrl, FileList.SavedPath(folder, current));
            Say(L.T("Ищу, чем отличается нынешняя сборка..."));
            return await Task.Run(() =>
            {
                NoScripts.RestoreLeft(game);
                var files = GameUpdate.Parse(list.Json, Graphics.Installed(Graphics.Parse(list.Json), game) ?? Graphics.Old);
                var path = Swap.KnownPath(folder, current, game);
                var known = GameUpdate.LoadInstalled(path);
                var plan = Swap.Prepare(folder, current, game, from, to, files, GameUpdate.Names(list.Json), known, !list.Saved);
                GameUpdate.SaveInstalled(path, known);
                Swap.DropOutdated(folder, files);
                return plan;
            });
        }

        /// <summary>Скачивает официальные файлы, которых не хватает, и меняет сборки местами.</summary>
        /// <returns>false, если игрок передумал.</returns>
        private async Task<bool> CommitSwapAsync(SwapPlan plan)
        {
            if (plan.Missing.Count > 0)
            {
                var stage = Path.Combine(folder, GameUpdate.StageFolder, plan.Project.Id);
                var missing = await Task.Run(() => plan.Missing.Where(f => !GameUpdate.IsStaged(stage, f)).ToList());
                if (missing.Count > 0 && !Confirm(L.T("Скачать официальные файлы?\n\nНынешняя сборка заменила их своими, а новой они нужны. Размер: {0}, с сервера {1}. В следующий раз скачивать не придётся.", Share.SizeText(missing.Sum(f => f.Size)), plan.Project.Title))) return false;
                await DownloadFilesAsync(missing, plan.Project, stage, L.T("Скачиваю файлы: "));
                await Task.Run(() => Swap.Keep(folder, stage, plan.Missing));
            }
            if (stopUpdate) throw new OperationCanceledException();
            if (Launch.IsGameRunning()) throw new IOException(L.T("сначала закройте игру"));
            installing = true;
            Say(L.T("Меняю файлы местами..."));
            await Task.Run(() => Swap.Run(folder, plan));
            return true;
        }

        private async Task SwitchBuildAsync(BuildRow row, string game)
        {
            if (checking) { Say(L.T("Подождите, идёт проверка файлов.")); return; }
            if (Launch.IsGameRunning()) { Say(L.T("Сначала закройте игру: сборки меняются файлами.")); return; }
            var current = project;
            var done = false;
            Busy(true);
            stopUpdate = false;
            try
            {
                if (filesLock == null) throw new IOException(L.T("файлы игры сейчас меняет другая копия лаунчера"));
                var from = Builds.List(folder, current, game).FirstOrDefault(b => b.Id != null && Builds.IsAt(b, game, folder));
                if (from == null) throw new IOException(L.T("в списке сборок не отмечено, какая сейчас стоит в игре"));
                done = await CommitSwapAsync(await PrepareSwapAsync(current, game, from, row.Build));
                if (done)
                {
                    KeepBuilds(current, GameFolder, game, null);
                    settings.GameFolders[current.Id] = row.Build.Folder;
                    Save();
                }
                Say(done ? L.T("Выбрана сборка «{0}».", row.Name) : L.T("Сборка не менялась."));
            }
            catch (Exception e)
            {
                Tell(!stopUpdate, stopUpdate ? L.T("Сборка не менялась.") : L.T("Не удалось переключить сборку: {0}.", Reason(e)));
            }
            finally
            {
                installing = false;
                Get<Button>("StopUpdate").Visibility = Visibility.Collapsed;
                Busy(false);
            }
            if (done) await BuildChangedAsync();
        }

        /// <summary>Новая сборка в той же игре. Нынешняя сохраняется целиком: её отличия остаются в папке builds.</summary>
        /// <returns>false, если игрок передумал.</returns>
        private async Task<bool> CreateLightAsync(Project current, string game, List<GameBuild> list, BuildQuestion q, SharedBuild shared)
        {
            var from = list.First(b => Builds.IsAt(b, game, folder));
            var isNew = from.Id == null;
            if (isNew) { from.Id = Swap.NewId(folder, current, list); from.Active = true; }
            var to = new GameBuild { Project = current.Id, Name = q.Name, Folder = from.Folder, Id = Swap.NewId(folder, current, list) };
            var part = Swap.Home(folder, to.Id) + Builds.Unfinished;
            var listed = false;
            var done = false;
            try
            {
                await Task.Run(() => Builds.RemoveUnfinished(folder));
                var plan = await PrepareSwapAsync(current, game, from, to);
                if (shared != null)
                {
                    Say(L.T("Ставлю моды..."));
                    await Task.Run(() =>
                    {
                        Directory.CreateDirectory(part);
                        Share.Place(shared, part, GameUpdate.Names(File.ReadAllText(FileList.SavedPath(folder, current))), n => { if (stopUpdate) throw new OperationCanceledException(); });
                        Directory.CreateDirectory(Swap.Home(folder, to.Id));
                        Directory.Move(part, Swap.FilesOf(folder, to.Id));
                    });
                    plan = await PrepareSwapAsync(current, game, from, to); // теперь известно, что принесёт новая сборка
                }
                list.Add(to);
                Builds.Save(folder, current, list);
                listed = true;
                var same = shared == null && !q.Clean;
                ScriptSets.Attach(folder, game, from.Id, same ? to.Id : null);
                if (same)
                {
                    var size = plan.Own.Sum(t => new FileInfo(Path.Combine(plan.Game, t)).Length);
                    await Task.Run(() => Swap.Branch(folder, plan, ShowCopy(size)));
                    done = true;
                }
                else done = await CommitSwapAsync(plan);
                return done;
            }
            finally
            {
                if (!done && !Swap.IsPending(folder))
                {
                    if (listed) { list.Remove(to); if (isNew) from.Active = true; Builds.Save(folder, current, list); }
                    var home = Swap.Home(folder, to.Id);
                    if (Directory.Exists(home) && !Directory.Exists(part)) Directory.Move(home, part);
                    Builds.Discard(part);
                }
            }
        }

        // ---------- Новая сборка ----------

        /// <summary>
        /// Создаёт сборку: копию нынешней, чистую игру или игру с модами друга. Нынешнюю игру только читает.
        /// Пока сборка не готова, её папка называется с .part, а при ошибке удаляется.
        /// </summary>
        /// <param name="shared">Файл друга или null.</param>
        private async Task CreateBuildAsync(SharedBuild shared)
        {
            if (found == null) { Say(L.T("Подождите, ищу игру на дисках.")); return; }
            if (!CanWork()) return;
            if (checking) { Say(L.T("Подождите, идёт проверка файлов.")); return; }
            var current = project;
            var source = GameFolder;
            if (source == null && shared == null) return;
            if (Launch.IsGameRunning()) { Say(L.T("Сначала закройте игру: пока она запущена, её файлы меняются.")); return; }
            if (!settings.BuildsBetaSeen)
            {
                if (!Confirm(L.T("Попробовать сборки?\n\nЭто BETA: возможны ошибки. При переключении сборок лаунчер меняет файлы прямо в папке игры. Если в ней есть скрипты или моды, которые жалко потерять, сначала сохраните их копию.\n\nБез сборок лаунчер работает с игрой как раньше."))) { Say(L.T("Сборка не создавалась.")); return; }
                settings.BuildsBetaSeen = true;
                Save();
            }
            var target = Builds.NewFolder(folder, current);
            var unfinished = target + Builds.Unfinished;
            var known = GameUpdate.InstalledPath(folder, current, target);
            var started = false; // до этого места на диске ничего не менялось
            var done = false;
            Busy(true);
            stopUpdate = false;
            try
            {
                if (filesLock == null) throw new IOException(L.T("файлы игры сейчас меняет другая копия лаунчера"));
                Say(L.T("Считаю размер игры..."));
                var list = Builds.List(folder, current, source);
                Builds.CopyPlan full = null;
                string copyProblem = null; // мешает только полной копии
                if (source != null)
                    try { full = await Task.Run(() => Builds.PlanCopy(source, folder)); }
                    catch (IOException e) { copyProblem = Reason(e); }
                var free = FreeSpace(folder);
                var size = (full == null ? 0 : full.Size) + (shared == null ? 0 : shared.Size);
                var q = new BuildQuestion
                {
                    Heading = shared == null ? L.T("Новая сборка") : L.T("Поставить сборку друга?"), Button = shared == null ? L.T("Создать") : L.T("Поставить"),
                    Others = list, WithKinds = shared == null, CanBeLight = source != null, Full = source == null,
                    Name = Builds.FreeName(list, shared == null || shared.Info.Name.Length == 0 ? L.T("Сборка") : shared.Info.Name),
                    Info = L.T("Хранятся только отличия от официальной игры: моды, скрипты и изменённые файлы. При переключении лаунчер меняет их местами в папке {0}. Две сборки одновременно не запустить.", source),
                    FullInfo = (source == null ? L.T("Игра скачается с сервера {0}, это около 11 ГБ.", current.Title) : L.T("Займёт на диске до {0}.", Share.SizeText(size))) +
                        (free < 0 ? "" : " " + L.T("Свободно {0}.", Share.SizeText(free))) + " " + L.T("Папка: {0}", target),
                    Warning = shared == null ? "" : L.T("Модов внутри: файлов {0}, {1}. Из них скриптов и программ: {2}. Они получат доступ к игре, вашему паролю и файлам. Ставьте, только если доверяете тому, кто прислал.", shared.Files.Count, Share.SizeText(shared.Size), shared.CodeCount) + (shared.Programs.Count == 0 ? "" : "\n\n" + L.T("Программы, которые загрузит игра: {0}.", Names(shared.Programs)))
                };
                if (!AskBuild(q)) { Say(L.T("Сборка не создавалась.")); return; }
                if (!q.Full)
                {
                    Get<Button>("StopUpdate").Visibility = Visibility.Visible;
                    done = await CreateLightAsync(current, source, list, q, shared);
                    if (done) Note(L.T("Сборка «{0}» готова и выбрана.", q.Name) + " " + L.T("Прежняя осталась в списке, к ней можно вернуться в любой момент."));
                    else Say(L.T("Сборка не создавалась."));
                }
                else
                {
                    if (free >= 0 && free < size + SpareSpace) throw new IOException(L.T("на диске лаунчера не хватает места, нужно {0}", Share.SizeText(size + SpareSpace)));
                    if (copyProblem != null) throw new IOException(copyProblem);
                    Get<Button>("StopUpdate").Visibility = Visibility.Visible;
                    started = true;
                    await Task.Run(() => { Builds.RemoveUnfinished(folder); File.Delete(known); }); // запись могла остаться от сборки, которую удалили вручную
                    if (shared != null || q.Clean) await MakeCleanAsync(current, source, unfinished, shared);
                    else
                    {
                        await Task.Run(() => Builds.Copy(full, unfinished, ShowCopy(full.Size)));
                        if (Portable.IsBeside(source, folder)) await Task.Run(() => GameUpdate.SaveInstalled(known, GameUpdate.LoadInstalled(GameUpdate.InstalledPath(folder, current, source))));
                    }

                    if (stopUpdate) throw new OperationCanceledException();
                    installing = true;
                    Get<Button>("StopUpdate").Visibility = Visibility.Collapsed;
                    await Task.Run(() => Builds.Finish(unfinished, target));
                    done = true;
                    if (shared == null && !q.Clean) CopyScriptSets(source, target);
                    settings.GameFolders[current.Id] = Portable.ToSaved(target, folder);
                    Save();
                    Note(L.T("Сборка «{0}» готова и выбрана.", q.Name) + (source == null ? "" : " " + L.T("Прежняя осталась в списке, к ней можно вернуться в любой момент.")));
                    KeepBuilds(current, source, target, q.Name);
                }
            }
            catch (Exception e)
            {
                if (Swap.IsPending(folder)) Fail(L.T("Не удалось создать сборку: {0}.", Reason(e))); // файлы вернёт следующий запуск, об этом сказано в самой ошибке
                else Tell(!stopUpdate, stopUpdate ? L.T("Создание сборки остановлено, прежняя игра не изменилась.") : L.T("Не удалось создать сборку: {0}. Прежняя игра не изменилась.", Reason(e)));
            }
            // Не в finally: компилятор C# 5 не умеет там ждать. Все ошибки уже пойманы выше.
            if (started && !done) await DiscardBuildAsync(unfinished, known);
            installing = false;
            Get<Button>("StopUpdate").Visibility = Visibility.Collapsed;
            Busy(false);
            if (done) await BuildChangedAsync();
        }

        private static async Task DiscardBuildAsync(string unfinished, string known)
        {
            await Task.Run(() =>
            {
                try { Builds.Discard(unfinished); File.Delete(known); }
                catch (IOException) { } // уберётся при следующем создании сборки
                catch (UnauthorizedAccessException) { }
            });
        }

        /// <summary>Собирает официальную игру: что совпадает, берёт из нынешней, остальное скачивает. Потом кладёт моды друга.</summary>
        private async Task MakeCleanAsync(Project current, string source, string unfinished, SharedBuild shared)
        {
            Say(L.T("Получаю список файлов..."));
            var json = (await FileList.LoadAsync(current.FilesUrl, FileList.SavedPath(folder, current))).Json;
            string graphics = null;
            if (source != null)
            {
                var plan = await Task.Run(() =>
                {
                    graphics = Graphics.Installed(Graphics.Parse(json), source);
                    var files = GameUpdate.Parse(json, graphics ?? Graphics.Old);
                    var differ = GameUpdate.Check(files, source, new Dictionary<string, string>());
                    // Файлы res игрок правит сам, поэтому сверка их пропускает. В чистую игру они скачаются заново.
                    var same = new HashSet<string>(files.Except(differ.Download).Except(differ.KeptFiles).Where(f => f.Type != "res" && !OldCasing.IsOurs(Path.Combine(source, f.Target), f.Hash)).Select(f => f.Target), StringComparer.OrdinalIgnoreCase);
                    return Builds.PlanCopy(source, folder, same.Contains);
                });
                await Task.Run(() => Builds.Copy(plan, unfinished, ShowCopy(plan.Size)));
            }
            else Directory.CreateDirectory(unfinished);

            var stage = Path.Combine(folder, GameUpdate.StageFolder, current.Id);
            List<GameFile> missing = null;
            var update = await Task.Run(() =>
            {
                var p = PlanUpdate(current, unfinished, json, graphics);
                missing = p.Unique.Where(f => !GameUpdate.IsStaged(stage, f)).ToList();
                return p;
            });
            if (update.Download.Count > 0)
            {
                await DownloadFilesAsync(missing, current, stage, L.T("Скачиваю файлы: "));
                Get<Button>("StopUpdate").Visibility = Visibility.Visible;
                Say(L.T("Проверяю скачанное и устанавливаю игру..."));
                await Task.Run(() => Install(current, unfinished, installed => GameUpdate.Install(update, unfinished, stage, NewBackup(), installed)));
            }
            if (shared == null) return;
            Say(L.T("Ставлю моды..."));
            await Task.Run(() => Share.Place(shared, unfinished, GameUpdate.Names(json), n => { if (stopUpdate) throw new OperationCanceledException(); }));
        }

        private Action<long> ShowCopy(long size)
        {
            var shown = -1L;
            return n =>
            {
                if (stopUpdate) throw new OperationCanceledException();
                var percent = size == 0 ? 100 : n * 100 / size;
                if (percent == shown) return;
                shown = percent;
                Window.Dispatcher.BeginInvoke(new Action(() => { if (switching && !stopUpdate && !installing) Say(L.T("Копирую игру: {0}% из {1}", percent, Share.SizeText(size))); }));
            };
        }

        /// <summary>Наборы скриптов записаны для папки игры, поэтому копии нужны свои. Без них она тоже работает.</summary>
        private void CopyScriptSets(string source, string target)
        {
            try
            {
                var sets = ScriptSets.Load(folder, source).Sets;
                if (sets.Count > 0) ScriptSets.Update(folder, target, g => g.Sets = sets);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // ---------- Поделиться ----------

        private string AskPath(string name)
        {
            var filter = L.T("Сборка Open Launcher") + "|*" + Share.Extension;
            if (name == null)
            {
                var open = new Microsoft.Win32.OpenFileDialog { Title = L.T("Выберите файл, который прислал друг"), Filter = filter };
                return open.ShowDialog(Window) == true ? open.FileName : null;
            }
            var save = new Microsoft.Win32.SaveFileDialog { Title = L.T("Куда сохранить файл для друга"), Filter = filter, FileName = name, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) };
            return save.ShowDialog(Window) == true ? save.FileName : null;
        }

        private async Task ShareBuildAsync()
        {
            var current = project;
            var game = GameFolder;
            if (game == null || !CanWork()) return;
            if (checking) { Say(L.T("Подождите, идёт проверка файлов.")); return; }
            Busy(true);
            stopUpdate = false;
            try
            {
                Say(L.T("Ищу моды в этой сборке..."));
                var json = (await FileList.LoadAsync(current.FilesUrl, FileList.SavedPath(folder, current))).Json;
                var nicks = settings.Nicks.Concat(new[] { settings.Nick }).ToList();
                var name = Builds.List(folder, current, game).First(b => Builds.IsAt(b, game, folder)).Name;
                var plan = await Task.Run(() =>
                {
                    var installed = Portable.IsBeside(game, folder) ? GameUpdate.LoadInstalled(GameUpdate.InstalledPath(folder, current, game)) : new Dictionary<string, string>();
                    return Share.Plan(game, json, Graphics.Installed(Graphics.Parse(json), game), installed, nicks);
                });
                if (plan.Items.Count == 0) { Say(L.T("В этой сборке нет модов, делиться нечем.")); return; }
                Say(L.T("Проверьте, что попадёт в файл."));
                var fileName = name;
                foreach (var c in Path.GetInvalidFileNameChars()) fileName = fileName.Replace(c, '_');
                var path = AskShare(plan, name) ? AskSharePath(fileName + Share.Extension) : null;
                if (path == null) { Say(L.T("Файл не создавался.")); return; }
                Get<Button>("StopUpdate").Visibility = Visibility.Visible;
                var size = plan.Items.Where(i => i.Chosen).Sum(i => i.Size);
                var shown = -1L;
                await Task.Run(() => Share.Write(plan, current, name, path, n =>
                {
                    if (stopUpdate) throw new OperationCanceledException();
                    var percent = size == 0 ? 100 : n * 100 / size;
                    if (percent == shown) return;
                    shown = percent;
                    Window.Dispatcher.BeginInvoke(new Action(() => { if (switching && !stopUpdate) Say(L.T("Собираю файл: {0}%", percent)); }));
                }));
                Note(L.T("Готово: {0}, {1}. Друг откроет его в своём лаунчере: «Сборки», «Открыть файл друга».", path, Share.SizeText(new FileInfo(path).Length)));
            }
            catch (Exception e) { Tell(!stopUpdate, stopUpdate ? L.T("Файл не создавался.") : L.T("Не удалось поделиться сборкой: {0}.", Reason(e))); }
            finally
            {
                Get<Button>("StopUpdate").Visibility = Visibility.Collapsed;
                Busy(false);
            }
        }

        private async Task ImportBuildAsync()
        {
            if (!CanWork()) return;
            var path = AskSharePath(null);
            if (path == null) return;
            SharedBuild shared;
            try { shared = await Task.Run(() => Share.Open(path)); }
            catch (Exception e) { Fail(L.T("Не удалось открыть сборку: {0}.", Reason(e))); return; }
            var wanted = Project.ById(shared.Info.Project);
            if (wanted != project) { Say(L.T("Это сборка для {0}. Сначала выберите {0} слева вверху.", wanted.Title)); return; }
            await FolderReadyAsync();
            await CreateBuildAsync(shared);
        }
    }
}
