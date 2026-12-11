using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using Nyangjari.App;
using Nyangjari.Core;
using TMPro;
using UIFramework;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.TestTools;
using VContainer;
using Object = UnityEngine.Object;

namespace Nyangjari.Tests
{
    public class CaptureTests : FlowTestBase
    {
        // Append each new view contract here. Screens not on top are pushed; the root Lobby is already shown.
        // Popups open over the Puzzle through the real flow (see the setup steps below).
        static readonly Type[] Views = { typeof(ILobbyScreenView), typeof(IPuzzleScreenView), typeof(IResultPopupView), typeof(IFailPopupView), typeof(IMessagePopupView), typeof(IBoxPopupView), typeof(ICollectionScreenView), typeof(IShopScreenView), typeof(IRoomScreenView), typeof(IDailyScreenView), typeof(IEventScreenView), typeof(ITwoCatScreenView), typeof(ISettingsScreenView) };
        static readonly string[] Langs = { "ko", "en", "ja" }; // en/ja: 1080x1920 only (see Snap)
        static readonly Vector2Int[] Sizes = { new Vector2Int(1080, 1920), new Vector2Int(1080, 2400) };

        // 1080x2400 simulates a punch-hole status bar: a 110 px top inset.
        static readonly Rect Notch = new Rect(0f, 0f, 1f, (2400f - 110f) / 2400f);

        // Non-null while NoTextOverflow runs: Snap then checks every language at both sizes instead of writing PNGs.
        List<string> overflows;

        [UnityTest, Explicit("Writes PNGs to .omc/artifacts/screenshots")]
        public IEnumerator CaptureAllScreens()
        {
            overflows = null;
            yield return WalkScreens();
        }

        [UnityTest]
        public IEnumerator NoTextOverflow()
        {
            overflows = new List<string>();
            yield return WalkScreens();
            Assert.IsEmpty(overflows, "TMP text drawn past its RectTransform:\n" + string.Join("\n", overflows));
        }

        IEnumerator WalkScreens()
        {
            IdleMotion.Still = true; // idle loops, pulses and count-ups hold still: the same frames every run (ResetSeams clears it)
            yield return Boot();
            // A lived-in save so the Lobby shows coins, a furnished room, cats and mixed lock states.
            var save = Container.Resolve<Game>().Save;
            save.coins = 1240;
            save.nextLevel = 20;
            foreach (var cat in new[] { 0, 3, 7, 12, 21, 28 }) Meta.AddCat(save, cat);
            save.equippedFurniture = new[] { 1, 2, 0, 1, 2, 0, 1, 2 };
            for (var slot = 0; slot < 8; slot++) save.ownedFurniture.Add(slot * 3 + save.equippedFurniture[slot]);
            Container.Resolve<Game>().Commit();
            var snapshot = JsonUtility.ToJson(save); // every language starts from the same save
            var cam = Object.FindAnyObjectByType<Canvas>().worldCamera;
            var root = Path.Combine(Directory.GetParent(Application.dataPath).FullName, ".omc", "artifacts", "screenshots");
            try
            {
                foreach (var lang in Langs)
                {
                    LocalizationSettings.SelectedLocale = LocalizationSettings.AvailableLocales.GetLocale(lang);
                    JsonUtility.FromJsonOverwrite(snapshot, save);
                    Container.Resolve<Game>().Commit();
                    foreach (var view in Views)
                    {
                        var screen = typeof(IPopupView).IsAssignableFrom(view) ? typeof(IPuzzleScreenView) : view;
                        if (screen == typeof(IPuzzleScreenView))
                            Container.Resolve<Game>().Play = new PlayRequest(GameMode.Main, 20); // 7x7, hard badge
                        if (!screen.IsInstanceOfType(TopView()))
                            yield return ((UniTask)typeof(Navigator).GetMethod(nameof(Navigator.PushAsync)).MakeGenericMethod(screen)
                                .Invoke(Navigator, new object[] { CancellationToken.None })).ToCoroutine();
                        if (view == typeof(IDailyScreenView))
                        {
                            // Unlocks on (nextLevel >= 300), a few stamps, a part-cleared week and two-cat list.
                            var s = Container.Resolve<Game>().Save;
                            s.nextLevel = 300;
                            foreach (var d in new[] { 20260301, 20260227, 20260215, 20260302 }) s.dailyStamps.Add(d);
                            s.eventWeek = WeeklyEvent.WeekId(Meta.ToInt(Today));
                            s.eventIndex = WeeklyEvent.Index(Meta.ToInt(Today));
                            s.eventCleared = new System.Collections.Generic.List<int> { 1, 2, 3, 4, 5, 6 };
                            s.twoCatNextLevel = 12;
                            Container.Resolve<Game>().Commit();
                        }
                        if (view == typeof(IResultPopupView)) yield return PlaceCats();
                        if (view == typeof(IFailPopupView))
                        {
                            yield return PlaceCats(2);
                            yield return PlaceWrongCats(3);
                        }
                        if (view == typeof(IMessagePopupView))
                        {
                            Container.Resolve<Game>().Save.coins = 300; // coin button enabled
                            Container.Resolve<Game>().Save.catHintStock = 0; // the paid popup, not the stock
                            yield return Click("CatHintButton");
                        }
                        if (view == typeof(IBoxPopupView))
                        {
                            Container.Resolve<Game>().Save.boxesPending = 2; // one stays pending for the Collection capture
                            Navigator.ShowPopupAsync<IBoxPopupView, BoxChoice>().Forget();
                        }
                        yield return Until(() => view.IsInstanceOfType(TopView()), view.Name);
                        yield return Snap(cam, root, lang, view.Name.Substring(1).Replace("View", ""));
                        if (view == typeof(IResultPopupView))
                        {
                            // The lowest grade, whose comment is the longest line.
                            Navigator.ShowPopupAsync<IResultPopupView, ClearResult, ResultChoice>(new ClearResult
                            {
                                Mode = GameMode.Main, TitleKey = "result_title", TitleArgs = new object[] { 20 }, HasNext = true, Coins = 44, Seconds = 222, Mistakes = 2, Hints = 1,
                            }).Forget();
                            yield return Until(() => Navigator.PopupCount == 2, "second Result");
                            yield return Snap(cam, root, lang, "ResultGradeDone");
                        }
                        if (view == typeof(IShopScreenView))
                        {
                            yield return Click("HintsTab");
                            yield return Snap(cam, root, lang, "ShopScreenHints");
                        }
                        if (view == typeof(IDailyScreenView))
                        {
                            yield return Click("PrevButton");
                            yield return Snap(cam, root, lang, "DailyScreenPrev");
                        }
                        if (view == typeof(IEventScreenView))
                        {
                            // The completion reveal, as the Puzzle presenter shows it.
                            var cfg = Container.Resolve<Game>().Config;
                            Navigator.ShowPopupAsync<IMessagePopupView, MessageArgs, MessageChoice>(new MessageArgs
                            {
                                TitleKey = "event_done_title", BodyKey = "event_done_cat", Args = new object[] { LocalizationSettings.StringDatabase.GetLocalizedString("UI", "cat_27") }, Icon = cfg.catSprites[27],
                            }).Forget();
                            yield return Until(() => TopView() is IMessagePopupView, "reveal popup");
                            yield return Snap(cam, root, lang, "EventReveal");
                        }
                        if (view == typeof(IBoxPopupView))
                        {
                            yield return Click("OpenButton");
                            yield return new WaitForSecondsRealtime(1.2f); // shake, burst, reveal
                            yield return Snap(cam, root, lang, "BoxReveal");
                        }
                        while (Navigator.PopupCount > 0) yield return Navigator.BackAsync().ToCoroutine();
                        yield return null;
                        while (Navigator.ScreenCount > 1) yield return Navigator.PopAsync().ToCoroutine();
                    }

                    // The Puzzle with an active Think highlight and banner naming a region (from the stock: no popup), and the
                    // stock badges counting down.
                    Container.Resolve<Game>().Play = new PlayRequest(GameMode.Main, 20);
                    yield return Navigator.PushAsync<IPuzzleScreenView>().ToCoroutine();
                    yield return Click("ThinkButton");
                    yield return Snap(cam, root, lang, "PuzzleThink");
                    while (Navigator.ScreenCount > 1) yield return Navigator.PopAsync().ToCoroutine();

                    // A 3-win streak: the level opens with the paw toast.
                    Container.Resolve<Game>().Save.winStreak = 3;
                    yield return Navigator.PushAsync<IPuzzleScreenView>().ToCoroutine();
                    yield return Snap(cam, root, lang, "PuzzleStreak");
                    Container.Resolve<Game>().Save.winStreak = 0;
                    while (Navigator.ScreenCount > 1) yield return Navigator.PopAsync().ToCoroutine();

                    // The colour-blind palette.
                    Container.Resolve<Game>().Save.colorblind = true;
                    Container.Resolve<Game>().Play = new PlayRequest(GameMode.Main, 20);
                    yield return Navigator.PushAsync<IPuzzleScreenView>().ToCoroutine();
                    yield return Snap(cam, root, lang, "PuzzleCvd");
                    Container.Resolve<Game>().Save.colorblind = false;
                    while (Navigator.ScreenCount > 1) yield return Navigator.PopAsync().ToCoroutine();

                    // First-run level 1: the rule card, then the Puzzle with the rule banner.
                    var game = Container.Resolve<Game>();
                    game.Save.tutorialDone = false;
                    game.Play = new PlayRequest(GameMode.Main, 1);
                    yield return Navigator.PushAsync<IPuzzleScreenView>().ToCoroutine();
                    yield return Until(() => TopView() is IMessagePopupView, "tutorial card");
                    yield return Snap(cam, root, lang, "TutorialCard");
                    yield return Navigator.BackAsync().ToCoroutine();
                    yield return Snap(cam, root, lang, "PuzzleTutorial");
                    game.Save.tutorialDone = true;
                    while (Navigator.ScreenCount > 1) yield return Navigator.PopAsync().ToCoroutine();

                    // In-game feedback (auto-X on): the half-way toast with "완성!" units and full region icons, then a cat breaking
                    // the row rule (yellow clash, shaking card), then on a fresh board a wrong cat that breaks nothing (toast).
                    game.Play = new PlayRequest(GameMode.Main, 20);
                    yield return Navigator.PushAsync<IPuzzleScreenView>().ToCoroutine();
                    yield return PlaceCats(4);
                    yield return Snap(cam, root, lang, "PuzzleMidGame");
                    yield return new WaitForSecondsRealtime(2f); // toast and floating labels gone
                    var board = PuzzleBoard.Board;
                    var cat = board.Level.solution[0];
                    yield return DoubleTapCell(Enumerable.Range(cat - cat % board.Grid.N, board.Grid.N).First(c => c != cat));
                    yield return Snap(cam, root, lang, "PuzzleMistake", .2f);
                    while (Navigator.ScreenCount > 1) yield return Navigator.PopAsync().ToCoroutine();
                    yield return Navigator.PushAsync<IPuzzleScreenView>().ToCoroutine();
                    yield return PlaceWrongCats(1);
                    yield return Snap(cam, root, lang, "PuzzleWrongToast");
                    while (Navigator.ScreenCount > 1) yield return Navigator.PopAsync().ToCoroutine();

                    // The largest boards: two-cat 10×10 (rule cards say 2) and 11×11.
                    game.Play = new PlayRequest(GameMode.TwoCat, 1);
                    yield return Navigator.PushAsync<IPuzzleScreenView>().ToCoroutine();
                    yield return PlaceCats(4);
                    yield return Snap(cam, root, lang, "PuzzleTwoCat");
                    while (Navigator.ScreenCount > 1) yield return Navigator.PopAsync().ToCoroutine();
                    game.Play = new PlayRequest(GameMode.Main, game.MainPack.levels.FindIndex(l => l.size == 11) + 1);
                    yield return Navigator.PushAsync<IPuzzleScreenView>().ToCoroutine();
                    yield return Snap(cam, root, lang, "Puzzle11");
                    while (Navigator.ScreenCount > 1) yield return Navigator.PopAsync().ToCoroutine();
                }
            }
            finally
            {
                cam.targetTexture = null;
                SafeArea.DebugOverride = null;
            }
        }

        IEnumerator Snap(Camera cam, string root, string lang, string name, float wait = .5f)
        {
            yield return new WaitForSecondsRealtime(wait); // fade-in and string loads
            foreach (var size in Sizes)
            {
                if (overflows == null && lang != "ko" && size.y == 2400) continue;
                SafeArea.DebugOverride = size.y == 2400 ? Notch : (Rect?)null;
                var rt = new RenderTexture(size.x, size.y, 24);
                cam.targetTexture = rt;
                yield return null; // canvas and safe area re-layout at the new size
                yield return new WaitForEndOfFrame();
                if (overflows != null) FindOverflows($"{name} {lang} {size.x}x{size.y}");
                else WritePng(rt, Path.Combine(root, $"{size.x}x{size.y}", lang, name + ".png"));
                cam.targetTexture = null;
                Object.Destroy(rt);
            }
        }

        // Text bounds (TMP line boxes of visible characters) past the text's own rect by more than 4 px, in screen pixels.
        void FindOverflows(string where)
        {
            var view = ((Component)TopView()).transform;
            foreach (var text in view.GetComponentsInChildren<TMP_Text>())
            {
                var b = text.textBounds;
                if (!text.enabled || b.size.x <= 0f) continue; // no visible characters
                var r = text.rectTransform.rect;
                var canvas = text.canvas.rootCanvas;
                var px = Mathf.Max(r.xMin - b.min.x, b.max.x - r.xMax, r.yMin - b.min.y, b.max.y - r.yMax)
                         * canvas.scaleFactor * text.transform.lossyScale.x / canvas.transform.lossyScale.x;
                if (px <= 4f) continue;
                var path = text.name;
                for (var t = text.transform.parent; t != view; t = t.parent) path = t.name + "/" + path;
                overflows.Add($"{where} {path} {px:F0}px \"{text.text}\"");
            }
        }

        static void WritePng(RenderTexture rt, string path)
        {
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            RenderTexture.active = prev;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.Destroy(tex);
            Debug.Log($"[Capture] {path}");
        }
    }
}
