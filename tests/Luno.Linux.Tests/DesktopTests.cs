// What the desktop's programs are asked for, and how what they answer is
// read: the file dialogs' filters and arguments, the notifications'
// arguments, and the appearance the desktop's settings describe.

using System;
using System.IO;
using System.Text;
using Luno.Platform;
using Luno.Testing;

namespace Luno.Linux.Tests;

internal static class DesktopTests
{
    internal static void Run()
    {
        Test.Run("FileFilter splits comdlg32's filter string, and adapts Windows' wildcard to Linux", () =>
        {
            const string filter = "PNG Images (*.png)|*.png|JPEG & WebP (*.jpg;*.webp)|*.jpg; *.webp|All Files (*.*)|*.*";
            FileFilter[] parsed = FileFilter.Parse(filter);
            Assert.Equal(3, parsed.Length, "three filters ");
            Assert.Equal("PNG Images (*.png)", parsed[0].Name, "first name ");
            Assert.Equal("*.png", string.Join(' ', parsed[0].Patterns), "first patterns ");
            Assert.Equal("JPEG & WebP (*.jpg;*.webp)", parsed[1].Name, "second name ");
            Assert.Equal("*.jpg *.webp", string.Join(' ', parsed[1].Patterns), "second patterns, trimmed ");
            Assert.Equal("*", parsed[2].Patterns[0], "*.* is every file ");

            Assert.Equal("*", FileFilter.Parse("All Files (*.*)|*.*")[0].Patterns[0], "the default filter ");
            Assert.Equal("*", FileFilter.Parse("")[0].Patterns[0], "no filter is every file ");
            Assert.Equal("*", FileFilter.Parse("  ")[0].Patterns[0], "blank is every file ");
            Assert.Equal("*", FileFilter.Parse("a filter with no patterns")[0].Patterns[0], "a name with no patterns ");
            Assert.Equal("*.txt", FileFilter.Parse("Text (*.txt)|*.txt")[0].Patterns[0], "one filter ");
        });

        Test.Run("zenity and kdialog are asked for an open dialog and a save dialog with the filter's patterns", () =>
        {
            const string pictures = "PNG Images (*.png)|*.png|JPEG (*.jpg)|*.jpg";
            string[] open = LinuxFileDialogs.ZenityArguments(save: false, string.Empty, pictures, "Open a picture");
            Assert.Equal(
                "--file-selection|--title|Open a picture|--file-filter|PNG Images (*.png) | *.png|--file-filter|JPEG (*.jpg) | *.jpg",
                string.Join("|", open), "zenity open ");
            string[] save = LinuxFileDialogs.ZenityArguments(save: true, "notes.txt", "Text (*.txt)|*.txt", "Save notes");
            Assert.Equal(
                "--file-selection|--title|Save notes|--save|--confirm-overwrite|--filename|notes.txt|--file-filter|Text (*.txt) | *.txt",
                string.Join("|", save), "zenity save ");
            string[] kdeOpen = LinuxFileDialogs.KdeArguments(save: false, string.Empty, pictures, "Open a picture");
            Assert.Equal("--title|Open a picture|--getopenfilename|.|*.png *.jpg", string.Join("|", kdeOpen), "kdialog open ");
            string[] kdeSave = LinuxFileDialogs.KdeArguments(save: true, "notes.txt", "Text (*.txt)|*.txt", "Save notes");
            Assert.Equal("--title|Save notes|--getsavefilename|notes.txt|*.txt", string.Join("|", kdeSave), "kdialog save ");
        });

        Test.Run("a dialog program's answer is the file on its first line, or none", () =>
        {
            Assert.Equal("/home/ana/pictures/sun.png", LinuxFileDialogs.FirstLine("/home/ana/pictures/sun.png\n"), "a file ");
            Assert.Equal("/tmp/a b.txt", LinuxFileDialogs.FirstLine("  /tmp/a b.txt  \r\n"), "trimmed ");
            Assert.Null(LinuxFileDialogs.FirstLine(string.Empty), "a cancelled dialog writes nothing ");
            Assert.Null(LinuxFileDialogs.FirstLine("\n"), "an empty line ");
            Assert.Null(LinuxFileDialogs.FirstLine(null), "a program that failed ");
        });

        Test.Run("notify-send is asked for a notification with the urgency of its icon", () =>
        {
            string[] info = LinuxNotificationCenter.Arguments(new Notification("1", "标题", "Body"));
            Assert.Equal("--urgency|low|--expire-time|5000|标题|Body", string.Join("|", info), "info ");
            string[] warning = LinuxNotificationCenter.Arguments(new Notification("1", "T", "B", NotificationIcon.Warning));
            Assert.Equal("--urgency|normal|--expire-time|5000|T|B", string.Join("|", warning), "warning ");
            string[] error = LinuxNotificationCenter.Arguments(new Notification("1", "T", "B", NotificationIcon.Error));
            Assert.Equal("--urgency|critical|T|B", string.Join("|", error), "an error stays until dismissed ");
            string[] silent = LinuxNotificationCenter.Arguments(new Notification("1", "T", "B", NotificationIcon.Info, Silent: true));
            Assert.Equal("--urgency|low|--expire-time|5000|--hint|BOOLEAN:suppress-sound:true|T|B", string.Join("|", silent), "silent ");
        });

        Test.Run("GTK's settings file says whether its applications prefer the dark theme", () =>
        {
            string directory = Path.Combine(Path.GetTempPath(), "luno-gtk-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(directory, "gtk-3.0"));
            try
            {
                Assert.False(LinuxTheme.GtkWantsDark(directory), "no settings ");

                File.WriteAllText(Path.Combine(directory, "gtk-3.0", "settings.ini"), "[Settings]\ngtk-theme-name=Adwaita\n");
                Assert.False(LinuxTheme.GtkWantsDark(directory), "no preference ");

                File.WriteAllText(Path.Combine(directory, "gtk-3.0", "settings.ini"), "[Settings]\n  gtk-application-prefer-dark-theme = true\n");
                Assert.True(LinuxTheme.GtkWantsDark(directory), "GTK 3 prefers dark ");

                Directory.CreateDirectory(Path.Combine(directory, "gtk-4.0"));
                File.WriteAllText(Path.Combine(directory, "gtk-4.0", "settings.ini"), "[Settings]\ngtk-application-prefer-dark-theme=false\n");
                Assert.False(LinuxTheme.GtkWantsDark(directory), "GTK 4's setting comes first ");

                File.Delete(Path.Combine(directory, "gtk-4.0", "settings.ini"));
                Assert.True(LinuxTheme.GtkWantsDark(directory), "GTK 3's setting stands ");
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        });

        Test.Run("the files of a drop are read off the drag's list of URIs, and nothing else is", () =>
        {
            const string list = "file:///home/me/one.txt\r\n# a comment\r\n\r\nfile:///home/me/two%20words.txt\r\nhttps://example.com/x\r\n"
                + "file://localhost/home/me/three.txt\nfile://server/share/four.txt\nfile:///home/me/%E4%B8%AD%E6%96%87%E5%90%8D.txt\r\n";
            Assert.Equal(
                "/home/me/one.txt,/home/me/two words.txt,/home/me/three.txt,/home/me/中文名.txt",
                string.Join(",", XdndTarget.Files(Encoding.UTF8.GetBytes(list))), "the files of the list ");
            Assert.Equal(0, XdndTarget.Files([]).Length, "an empty list ");
            Assert.Equal(0, XdndTarget.Files("https://example.com/only"u8).Length, "no files ");
        });

        Test.Run("XdndTarget formats text/uri-list and gnome-copied-files roundtrip with spaces and UTF-8", () =>
        {
            string[] paths = ["/home/me/hello world.txt", "/home/me/中文文档.md"];
            byte[] uriList = XdndTarget.FormatUriList(paths);
            string[] parsedUri = XdndTarget.Files(uriList);
            Assert.Equal(2, parsedUri.Length, "uri-list roundtrip count ");
            Assert.Equal(paths[0], parsedUri[0], "uri-list path 0 ");
            Assert.Equal(paths[1], parsedUri[1], "uri-list path 1 ");

            byte[] gnome = XdndTarget.FormatGnomeCopiedFiles(paths);
            string gnomeText = Encoding.UTF8.GetString(gnome);
            Assert.True(gnomeText.StartsWith("copy\nfile://", StringComparison.Ordinal), "gnome-copied-files header");
            string[] parsedGnome = XdndTarget.Files(gnome);
            Assert.Equal(2, parsedGnome.Length, "gnome-copied-files roundtrip count ");
            Assert.Equal(paths[1], parsedGnome[1], "gnome-copied-files utf8 path ");
        });
    }
}
