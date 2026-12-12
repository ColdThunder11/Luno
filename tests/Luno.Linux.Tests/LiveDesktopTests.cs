// The clipboard, the drag and drop of files and the tray on a live display,
// with XClient as the desktop's other side of each.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using Luno.Linux.Interop;
using Luno.Platform;
using Luno.Testing;

namespace Luno.Linux.Tests;

internal static class LiveDesktopTests
{
    internal static void Run()
    {
        if (!Live.Reachable)
        {
            return; // Live.SaySkipped said it
        }
        Test.Run("[linux] the clipboard: what the app copies, another client takes by the selection's protocol, and what another copies, the app pastes", () =>
        {
            Live.Run(new ClipboardProbe(), timeoutMs: 25000);
        });
        Test.Run("[linux] files dragged from another client are dropped on a window, by the drag and drop protocol", () =>
        {
            Live.Run(new DropProbe());
        });
        Test.Run("[linux] a tray's manager docks a tray icon, which shows the icon and tells of clicks", () =>
        {
            Live.Run(new TrayProbe());
        });
    }

    private static string Utf8(byte[] bytes) => Encoding.UTF8.GetString(bytes);

    /// <summary>The words of a property whose format is 32 bits, as XProperties.Bytes packs them.</summary>
    private static long[] Words(byte[] packed)
    {
        var words = new long[packed.Length / 4];
        for (int i = 0; i < words.Length; i++)
        {
            words[i] = BinaryPrimitives.ReadInt32LittleEndian(packed.AsSpan(i * 4, 4));
        }
        return words;
    }

    /// <summary>The app's side of the clipboard, the other client on the other.</summary>
    private sealed class ClipboardProbe : Probe
    {
        private const string Text = "héllo 剪贴板 ✓";
        private static readonly string Big = new string('x', (1 << 20) + 40_000) + " 结尾";
        private static readonly string OthersBig = new string('y', 120_000) + " fin";
        private XClient? _client;

        public override void Ready()
        {
            _client = new XClient();
            Backend.Clipboard.WriteText(Text);
            Steps(Owned, TargetsTaken, TextTaken, RefusedTaken, LatinTaken, NotLatinTaken, BigAsked);
        }

        /// <summary>What a test reading the clipboard waits for: the other client's answer.</summary>
        private string Paste()
        {
            Backend.WhileWaiting = _client!.Poll;
            try
            {
                return Backend.Clipboard.ReadText();
            }
            finally
            {
                Backend.WhileWaiting = null;
            }
        }

        private void Owned()
        {
            Atoms atoms = Backend.Atoms;
            Assert.Equal(Backend.ClipboardSink.Window, _client!.Owner(atoms.Clipboard), "the window that owns the clipboard ");
            _client.Ask(atoms.Clipboard, atoms.Targets);
        }

        private void TargetsTaken()
        {
            Atoms atoms = Backend.Atoms;
            _client!.Poll();
            Assert.True(_client.Answered, "the targets came ");
            long[] targets = Words(_client.Answer);
            foreach (nint target in new[] { atoms.Targets, atoms.Utf8String, atoms.TextPlain, Xa.String })
            {
                Assert.True(Array.IndexOf(targets, (long)target) >= 0, "the targets name " + target);
            }
            _client.Ask(atoms.Clipboard, atoms.Utf8String);
        }

        private void TextTaken()
        {
            Atoms atoms = Backend.Atoms;
            _client!.Poll();
            Assert.True(_client.Answered, "the text came ");
            Assert.Equal(Text, Utf8(_client.Answer), "the text, as UTF-8 ");
            // A target there is no text in is refused, not answered empty.
            _client.Ask(atoms.Clipboard, Xlib.XInternAtom(_client.Display, "image/png", 0));
        }

        private void RefusedTaken()
        {
            Atoms atoms = Backend.Atoms;
            _client!.Poll();
            Assert.True(_client.Answered, "the refusal came ");
            Assert.Equal(0, _client.Answer.Length, "nothing comes with a refusal ");
            // The old encoding has the Western characters.
            Backend.Clipboard.WriteText("café");
            _client.Ask(atoms.Clipboard, Xa.String);
        }

        private void LatinTaken()
        {
            Atoms atoms = Backend.Atoms;
            _client!.Poll();
            Assert.True(_client.Answered, "the text came in the old encoding ");
            Assert.Equal("caf\xe9", Encoding.Latin1.GetString(_client.Answer), "the text, as Latin-1 ");
            Backend.Clipboard.WriteText(Text);
            _client.Ask(atoms.Clipboard, Xa.String);
        }

        private void NotLatinTaken()
        {
            Atoms atoms = Backend.Atoms;
            _client!.Poll();
            Assert.True(_client.Answered, "the refusal came ");
            Assert.Equal(0, _client.Answer.Length, "text the old encoding has not is refused ");
            // The app's own copying is read back without the server.
            Assert.Equal(Text, Backend.Clipboard.ReadText(), "the app's own copying ");
            Backend.Clipboard.WriteText(Big);
            _client.Ask(atoms.Clipboard, atoms.Utf8String);
        }

        private void BigAsked()
        {
            // The pieces come as the other client takes them, turn by turn.
            When("the text to come in pieces", () => { _client!.Poll(); return _client.Answered; }, 8000, BigTaken);
        }

        private void BigTaken()
        {
            Assert.Equal(5, _client!.Pieces, "the pieces the text came in ");
            Assert.Equal(Big, Utf8(_client.Answer), "the text, as it was copied ");
            After(60, FromAnother);
        }

        private void FromAnother()
        {
            Atoms atoms = Backend.Atoms;
            _client!.Copy(atoms.Clipboard, "from the other client");
            Assert.Equal("from the other client", Paste(), "what another client copied ");
            After(60, BigFromAnother);
        }

        private void BigFromAnother()
        {
            Atoms atoms = Backend.Atoms;
            _client!.Copy(atoms.Clipboard, OthersBig);
            string pasted = Paste();
            // The desktop's clipboard manager may take the clipboard from the
            // client while it answers: what the app pasted is the manager's then.
            if (_client.Owner(atoms.Clipboard) == _client.Window)
            {
                Assert.True(pasted == OthersBig, $"what another client copied, in pieces: {pasted.Length} of {OthersBig.Length} characters came, the last ones \"{pasted[Math.Max(0, pasted.Length - 24)..]}\" ");
                Assert.Equal(3, _client.PiecesGivenTo(Backend.ClipboardSink.Window), "the pieces the paste went in ");
            }
            else
            {
                Console.WriteLine("  a clipboard manager took the clipboard while it was copied to the client");
            }
            After(60, Selected);
        }

        private void Selected()
        {
            Atoms atoms = Backend.Atoms;
            _client!.LetGo(atoms.Clipboard);
            _client.Copy(Xa.Primary, "selected with the pointer");
            // A desktop's clipboard manager may take the clipboard back to keep
            // what was copied: it is given time to.
            After(150, ClipboardFree);
        }

        private void ClipboardFree()
        {
            Atoms atoms = Backend.Atoms;
            if (_client!.Owner(atoms.Clipboard) == 0 && _client.Owner(Xa.Primary) == _client.Window)
            {
                // Nothing is on the clipboard: what the pointer selected is pasted.
                string pasted = Paste();
                if (_client.Owner(Xa.Primary) == _client.Window)
                {
                    Assert.Equal("selected with the pointer", pasted, "the pointer's selection ");
                    _client.LetGo(Xa.Primary);
                    double start = Backend.Now;
                    Assert.Equal(string.Empty, Paste(), "a paste from no selection ");
                    Assert.True(Backend.Now - start < 200, "it does not wait for an owner there is not ");
                }
                else
                {
                    Console.WriteLine("  a clipboard manager took the pointer's selection while it was pasted");
                }
            }
            else
            {
                Console.WriteLine("  a clipboard manager keeps the clipboard here: the pointer's selection is not pasted over it");
            }
            After(60, Silent);
        }

        private void Silent()
        {
            // An owner that does not answer is not waited for forever.
            Atoms atoms = Backend.Atoms;
            _client!.Silent = true;
            _client.Copy(atoms.Clipboard, "never answered");
            double start = Backend.Now;
            Assert.Equal(string.Empty, Paste(), "a paste from an owner that keeps silent ");
            double waited = Backend.Now - start;
            Assert.True(waited >= 1000 && waited < 4000, $"it waited {waited:F0} ms ");
            Backend.ClipboardSink.Dispose();
            Done();
        }

        internal override void Finally()
        {
            _client?.Dispose();
        }
    }

    /// <summary>A window of the app's, and the other client as the drag's source.</summary>
    private sealed unsafe class DropProbe : Probe
    {
        private const string Uris = "file:///tmp/one.txt\r\nfile:///tmp/two%20words.txt\r\n# a comment\r\n\r\nhttps://example.com/x\r\nfile:///tmp/three.txt\n";

        private sealed class DropHandler(DropProbe probe) : WindowHandler
        {
            public override void FilesDropped(string[] paths) => probe._dropped = paths;
        }

        private XClient? _client;
        private LinuxWindow? _window;
        private nint _source;
        private string[]? _dropped;

        public override void Ready()
        {
            _client = new XClient();
            _window = (LinuxWindow)Backend.NewWindow(
                new WindowOptions { Title = "Luno Linux test · 拖放", Width = 200, Height = 120, Center = true },
                new DropHandler(this));
            _window.Show();
            Xlib.XSync(Backend.Display, 0); // what the window was made with is on the server now
            Atoms atoms = Backend.Atoms;
            Assert.Equal("5", string.Join(",", _client!.Words(_window.Handle, atoms.XdndAware)), "the window says it takes drops, by the fifth version of the protocol ");
            // The source: a window that speaks the protocol, owning what it drags.
            _source = _client.NewWindow(0);
            _client.Set(_source, atoms.XdndAware, Xa.Atom, 5L);
            _client.Copy(atoms.XdndSelection, Uris);
            Steps(Drag);
        }

        private (int X, int Y) Inside()
        {
            (int x, int y) = _client!.Place(_window!.Handle);
            return (x + 40, y + 40);
        }

        private void Drag()
        {
            Atoms atoms = Backend.Atoms;
            nint window = _window!.Handle;
            (int x, int y) = Inside();
            // What is dragged comes over the window, saying what it carries, then where the pointer is.
            _client!.Send(window, window, atoms.XdndEnter, _source, 5, atoms.TextUriList, 0, 0);
            _client.Send(window, window, atoms.XdndPosition, _source, (nint)(((uint)x << 16) | (uint)y), 0, atoms.XdndActionCopy, _source);
            When("the window to answer what it takes", () => { _client.Poll(); return _client.HasMessage(atoms.XdndStatus); }, 3000, StatusTaken);
        }

        private void StatusTaken()
        {
            Atoms atoms = Backend.Atoms;
            var status = _client!.TakeMessage(atoms.XdndStatus);
            Assert.True(status is not null, "the status came ");
            Assert.Equal(_source, status.GetValueOrDefault().Window, "the status goes to the source ");
            Assert.Equal(_window!.Handle, status.GetValueOrDefault().Data[0], "and is about the window ");
            Assert.Equal(1L, status.GetValueOrDefault().Data[1] & 1, "the window takes the drop ");
            Assert.Equal(atoms.XdndActionCopy, status.GetValueOrDefault().Data[3], "as a copy ");
            _client.Send(_window.Handle, _window.Handle, atoms.XdndDrop, _source, 0);
            When("the files to be dropped", () => { _client.Poll(); return _dropped is not null; }, 3000, Dropped);
        }

        private void Dropped()
        {
            Atoms atoms = Backend.Atoms;
            Assert.Equal("/tmp/one.txt,/tmp/two words.txt,/tmp/three.txt", string.Join(",", _dropped!), "the files of the drop ");
            When("the source to be told how the drop went", () => { _client!.Poll(); return _client.HasMessage(atoms.XdndFinished); }, 3000, Unpositioned);
        }

        private void Unpositioned()
        {
            Atoms atoms = Backend.Atoms;
            var finished = _client!.TakeMessage(atoms.XdndFinished);
            Assert.True(finished is not null, "the finish came ");
            Assert.Equal(_source, finished.GetValueOrDefault().Window, "the finish goes to the source ");
            Assert.Equal(1L, finished.GetValueOrDefault().Data[1], "the drop was taken ");
            Assert.Equal(atoms.XdndActionCopy, finished.GetValueOrDefault().Data[2], "as a copy ");

            // Let go without the window having heard where the pointer is: the
            // window asks, and takes the drop where the answer comes.
            _dropped = null;
            nint window = _window!.Handle;
            _client.Send(window, window, atoms.XdndEnter, _source, 5, atoms.TextUriList, 0, 0);
            _client.Send(window, window, atoms.XdndDrop, _source, 0);
            When("the window to ask where the pointer is", () => { _client.Poll(); return _client.HasMessage(atoms.XdndStatus); }, 3000, Asked);
        }

        private void Asked()
        {
            Atoms atoms = Backend.Atoms;
            var status = _client!.TakeMessage(atoms.XdndStatus);
            Assert.True(status is not null, "the status came ");
            Assert.Equal(1L | 2L, status.GetValueOrDefault().Data[1] & 3, "the window takes the drop, and asks where the pointer is ");
            (int x, int y) = Inside();
            nint window = _window!.Handle;
            _client.Send(window, window, atoms.XdndPosition, _source, (nint)(((uint)x << 16) | (uint)y), 123, atoms.XdndActionCopy, _source);
            When("the files to be dropped where the pointer is", () => { _client.Poll(); return _dropped is not null; }, 3000, NoFiles);
        }

        private void NoFiles()
        {
            Assert.Equal(3, _dropped!.Length, "the files came after the asking ");
            When("the source to be told how that drop went", () => { _client!.Poll(); return _client.HasMessage(Backend.Atoms.XdndFinished); }, 3000, FinishedAgain);
        }

        private void FinishedAgain()
        {
            Atoms atoms = Backend.Atoms;
            var finished = _client!.TakeMessage(atoms.XdndFinished);
            Assert.True(finished is not null, "the finish came ");
            Assert.Equal(1L, finished.GetValueOrDefault().Data[1], "that drop was taken too ");
            // What is dragged without files is not taken.
            _dropped = null;
            nint window = _window!.Handle;
            _client.Send(window, window, atoms.XdndEnter, _source, 5, atoms.TextPlain, 0, 0);
            _client.Send(window, window, atoms.XdndPosition, _source, 0, 0, atoms.XdndActionCopy, _source);
            When("the window to say it takes no text", () => { _client.Poll(); return _client.HasMessage(atoms.XdndStatus); }, 3000, NotTaken);
        }

        private void NotTaken()
        {
            Atoms atoms = Backend.Atoms;
            var status = _client!.TakeMessage(atoms.XdndStatus);
            Assert.True(status is not null, "the status came ");
            Assert.Equal(0L, status.GetValueOrDefault().Data[1] & 1, "the window takes no drop of text ");
            nint window = _window!.Handle;
            _client.Send(window, window, atoms.XdndDrop, _source, 0);
            When("the source to be told the drop was not taken", () => { _client.Poll(); return _client.HasMessage(atoms.XdndFinished); }, 3000, Finished);
        }

        private void Finished()
        {
            Atoms atoms = Backend.Atoms;
            var finished = _client!.TakeMessage(atoms.XdndFinished);
            Assert.True(finished is not null, "the finish came ");
            Assert.Equal(0L, finished.GetValueOrDefault().Data[1], "the drop was not taken ");
            Assert.Equal(0L, finished.GetValueOrDefault().Data[2], "with no action ");
            Assert.True(_dropped is null, "nothing was dropped on the app ");
            _window!.Close();
            Done();
        }

        internal override void Finally()
        {
            _client?.Dispose();
        }
    }

    /// <summary>The app's tray icon, the other client as the tray's manager.</summary>
    private sealed class TrayProbe : Probe
    {
        private XClient? _client;
        private nint _tray;
        private LinuxTrayIcon? _icon, _late;
        private int _clicks, _rightClicks;

        public override void Ready()
        {
            _client = new XClient();
            // The tray's manager: the owner of the screen's tray selection, with a window of its own.
            _tray = _client.NewWindow(0);
            _client.MakeUnmanaged(_tray); // as a tray's window is: no window manager takes it
            Atoms atoms = Backend.Atoms;
            Xlib.XSetSelectionOwner(_client.Display, atoms.NetSystemTray, _tray, 0);
            Xlib.XSync(_client.Display, 0);
            Assert.Equal(_tray, _client.Owner(atoms.NetSystemTray), "the manager took the tray's selection ");
            Assert.True(Backend.Capabilities.TrayIcon);
            _icon = (LinuxTrayIcon)Backend.CreateTrayIcon("Luno test", () => _clicks++, () => _rightClicks++);
            _client.Show(_tray, 100, 100);
            When("the icon's window to show", () => Observer.IsViewable(_icon.Handle), 3000, Found);
        }

        private void Found()
        {
            nint plug = _icon!.Handle;
            Assert.True(_client!.IsEmbedded(plug), "the icon's window says it is to be embedded, by XEmbed ");
            Assert.False(_icon.Docked, "no tray took it yet ");
            // The tray takes the window in, makes it its size, and says so.
            _client.TakeIn(plug, _tray);
            _client.Show(plug, 32, 32);
            _client.Send(plug, plug, Backend.Atoms.Xembed, 0, 0, _tray, 0, 0);
            When("the tray to have taken the icon in", () => _icon.Docked, 3000, Docked);
        }

        private void Docked()
        {
            nint plug = _icon!.Handle;
            // A red icon, with its corner transparent.
            var rgba = new byte[4 * 4 * 4];
            for (int i = 0; i < 16; i++)
            {
                rgba[i * 4] = 255;
                rgba[i * 4 + 3] = 255;
            }
            Array.Clear(rgba, 0, 4);
            _icon.SetIcon(rgba, 4, 4);
            // What the server clears a window of is drawn again as the app is
            // told: the icon fills the window at the size the tray gave it.
            When("the icon to fill its window", () => ShowsIcon(plug), 3000, Drawn);
        }

        /// <summary>Whether the icon is in the window as drawn: red over all
        /// of it but the transparent corner, where the background shows.</summary>
        private bool ShowsIcon(nint plug)
        {
            if (!Observer.IsViewable(plug))
            {
                return false;
            }
            uint corner = Observer.Pixel(plug, 2, 2);
            return Observer.Pixel(plug, 16, 16) == 0xff0000 && Observer.Pixel(plug, 31, 31) == 0xff0000
                && (corner & 0xffffff) != 0 && corner != 0xff0000;
        }

        private void Drawn()
        {
            nint plug = _icon!.Handle;
            _client!.Click(plug, 1);
            _client.Click(plug, 3);
            When("the clicks to reach the app", () => _clicks == 1 && _rightClicks == 1, 3000, Clicked);
        }

        private void Clicked()
        {
            nint plug = _icon!.Handle;
            _icon.Visible = false;
            When("the icon to go off the tray", () => !Observer.IsViewable(plug), 3000, Hidden);
        }

        private void Hidden()
        {
            nint plug = _icon!.Handle;
            _icon.Visible = true;
            When("the icon to come back", () => Observer.IsViewable(plug), 3000, Shown);
        }

        private void Shown()
        {
            nint plug = _icon!.Handle;
            Assert.True(Array.IndexOf(_client!.Children(_tray), plug) >= 0, "the window is still the tray's ");
            _icon.Dispose();
            When("the window to be gone", () => Array.IndexOf(_client.Children(_tray), plug) < 0, 3000, Gone);
        }

        private void Gone()
        {
            // Where the desktop has no tray, the icon waits off the screen, and
            // shows when one comes.
            Atoms atoms = Backend.Atoms;
            _client!.LetGo(atoms.NetSystemTray);
            Assert.False(Backend.Capabilities.TrayIcon);
            _late = (LinuxTrayIcon)Backend.CreateTrayIcon("Luno late icon");
            Assert.False(Observer.IsViewable(_late.Handle), "without a tray, nothing shows ");
            Xlib.XSetSelectionOwner(_client.Display, atoms.NetSystemTray, _tray, 0);
            Xlib.XFlush(_client.Display);
            When("the icon to show once a tray came", () => Observer.IsViewable(_late.Handle), 4000, LateShown);
        }

        private void LateShown()
        {
            Assert.True(_client!.IsEmbedded(_late!.Handle), "the icon that waited says it is to be embedded ");
            Done();
        }

        internal override void Finally()
        {
            _client?.Dispose();
        }
    }
}
