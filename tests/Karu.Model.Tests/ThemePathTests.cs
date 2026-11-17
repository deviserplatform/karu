using Karu.Model.Diagnostics;
using Karu.Model.Themes;

namespace Karu.Model.Tests;

/// <summary>The safe shared theme reader (design D7, task 3.2): slug and containment checks, link refusal on every read, missing and
/// unreadable files, relative positioned diagnostics without absolute paths or exception text.</summary>
public sealed class ThemePathTests : IDisposable
{
    const string Good = ":root {\n  --color-primary-600: #0b5cad;\n}\n";
    static readonly ThemeSelection Sel = new("brand", "app.yaml", 5, 8);

    readonly string _base = Path.Combine(Path.GetTempPath(), "karu-theme-path-" + Guid.NewGuid().ToString("N"));
    string Root => Path.Combine(_base, "model");
    string Outside => Path.Combine(_base, "outside");

    public ThemePathTests()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Outside);
    }

    public void Dispose()
    {
        try { Directory.Delete(_base, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    string ThemeDir(string name = "brand") => Path.Combine(Root, "themes", name);
    string ThemeCssPath(string name = "brand") => Path.Combine(ThemeDir(name), "theme.css");

    void Write(string css, string name = "brand")
    {
        Directory.CreateDirectory(ThemeDir(name));
        File.WriteAllText(ThemeCssPath(name), css);
    }

    /// <summary>Creates a symbolic link; false when the platform or privileges do not allow it (e.g. Windows without developer mode).</summary>
    static bool TryLink(string link, string target, bool directory)
    {
        try
        {
            if (directory) Directory.CreateSymbolicLink(link, target); else File.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { return false; }
    }

    static Diagnostic Refused(ThemeReadResult r)
    {
        Assert.False(r.Succeeded);
        Assert.Null(r.Theme);
        return Assert.Single(r.Diagnostics);
    }

    void AssertRefused(ThemeReadResult r, string reason, ThemeSelection? sel = null)
    {
        sel ??= Sel;
        var d = Refused(r);
        Assert.Equal((Severity.Error, Codes.ThemeResource, "app.yaml", 5, 8), (d.Severity, d.Code, d.File, d.Line, d.Col));
        Assert.Equal($"theme '{sel.Name}': cannot read themes/{sel.Name}/theme.css ({reason})", d.Message);
        AssertNoLeak(d);
    }

    void AssertNoLeak(Diagnostic d)
    {
        var text = d.ToString();
        Assert.DoesNotContain(_base, text);
        Assert.DoesNotContain(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), text);
        Assert.DoesNotContain("Exception", text);
        Assert.DoesNotContain("Access to the path", text);
        Assert.DoesNotContain("Could not find", text);
        Assert.False(Path.IsPathRooted(d.File));
    }

    [Fact]
    public void A_valid_theme_is_read_with_relative_path_text_and_manifest_position()
    {
        Write(Good);
        var r = ThemeFiles.Read(Root, Sel);
        Assert.True(r.Succeeded);
        Assert.Empty(r.Diagnostics);
        var t = r.Theme!;
        Assert.Equal(("brand", "themes/brand/theme.css", Good, "app.yaml", 5, 8), (t.Name, t.RelativePath, t.Text, t.File, t.Line, t.Col));
        Assert.Equal(Sel, t.Selection);
        Assert.Equal("themes/brand/theme.css", Sel.RelativePath);
        Assert.Equal("themes/brand/theme.css", ThemeFiles.RelativePath("brand"));
    }

    [Fact]
    public void A_root_with_a_trailing_separator_or_a_relative_form_reads_the_same_theme()
    {
        Write(Good);
        Assert.Equal(Good, ThemeFiles.Read(Root + Path.DirectorySeparatorChar, Sel).Theme!.Text);
        Assert.Equal(Good, ThemeFiles.Read(Path.Combine(Root, "themes", ".."), Sel).Theme!.Text);
    }

    [Fact]
    public void A_BOM_is_removed_and_CRLF_is_kept_in_the_text()
    {
        Directory.CreateDirectory(ThemeDir());
        File.WriteAllBytes(ThemeCssPath(), [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(":root {\r\n  --a: 1;\r\n}\r\n")]);
        var r = ThemeFiles.Read(Root, Sel);
        Assert.Equal(":root {\r\n  --a: 1;\r\n}\r\n", r.Theme!.Text);
    }

    [Fact]
    public void A_second_BOM_is_rejected_instead_of_validating_different_text_from_the_returned_stylesheet()
    {
        Directory.CreateDirectory(ThemeDir());
        File.WriteAllBytes(ThemeCssPath(), [0xEF, 0xBB, 0xBF, 0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(Good)]);
        var r = ThemeFiles.Read(Root, Sel);
        Assert.False(r.Succeeded);
        Assert.Null(r.Theme);
        var d = Assert.Single(r.Diagnostics);
        Assert.Equal((Codes.ThemeCssLine, "themes/brand/theme.css", 1, 1), (d.Code, d.File, d.Line, d.Col));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../outside")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("/etc")]
    [InlineData("C:")]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("Brand")]
    [InlineData("1brand")]
    [InlineData("-brand")]
    [InlineData("brand_x")]
    [InlineData("brand\n")]
    [InlineData("brand ")]
    public void A_name_that_is_not_a_slug_is_outside_the_model_and_nothing_is_read(string name)
    {
        // A decoy at the traversal target would be flagged KARU608 if it were ever read.
        Directory.CreateDirectory(Path.Combine(Outside, "outside"));
        File.WriteAllText(Path.Combine(Outside, "outside", "theme.css"), "body {\n");
        Directory.CreateDirectory(Path.Combine(Root, "themes"));
        File.WriteAllText(Path.Combine(Outside, "theme.css"), "body {\n");

        var sel = new ThemeSelection(name, "app.yaml", 5, 8);
        AssertRefused(ThemeFiles.Read(Root, sel), "path is outside model", sel);
        Assert.False(ThemeFiles.IsValidName(name));
    }

    [Fact]
    public void The_name_pattern_matches_the_manifest_schema()
    {
        Assert.Equal("^[a-z][a-z0-9-]*\\z", ThemeFiles.NamePattern.ToString());
        Assert.All(new[] { "a", "backoffice", "my-brand-2", "a--b" }, n => Assert.True(ThemeFiles.IsValidName(n)));
        Assert.False(ThemeFiles.IsValidName(null));
    }

    [Fact]
    public void A_missing_root_themes_folder_theme_folder_or_file_is_missing()
    {
        AssertRefused(ThemeFiles.Read(Path.Combine(_base, "nope"), Sel), "missing");
        AssertRefused(ThemeFiles.Read(Root, Sel), "missing");
        Directory.CreateDirectory(Path.Combine(Root, "themes"));
        AssertRefused(ThemeFiles.Read(Root, Sel), "missing");
        Directory.CreateDirectory(ThemeDir());
        AssertRefused(ThemeFiles.Read(Root, Sel), "missing");
        Write(Good, "other");
        AssertRefused(ThemeFiles.Read(Root, Sel), "missing");
    }

    [Fact]
    public void A_file_where_a_folder_is_expected_is_missing_and_a_folder_named_theme_css_is_unreadable()
    {
        File.WriteAllText(Path.Combine(Root, "themes"), "x");
        AssertRefused(ThemeFiles.Read(Root, Sel), "missing");
        File.Delete(Path.Combine(Root, "themes"));
        Directory.CreateDirectory(ThemeCssPath());
        AssertRefused(ThemeFiles.Read(Root, Sel), "unreadable");
    }

    [Fact]
    public void Invalid_UTF8_and_oversized_files_are_unreadable()
    {
        Directory.CreateDirectory(ThemeDir());
        File.WriteAllBytes(ThemeCssPath(), [0x3a, 0x72, 0xFF, 0xFE, 0x0A]);
        AssertRefused(ThemeFiles.Read(Root, Sel), "unreadable");

        File.WriteAllText(ThemeCssPath(), "/*" + new string('x', ThemeFiles.MaxBytes) + "*/\n");
        AssertRefused(ThemeFiles.Read(Root, Sel), "unreadable");

        File.WriteAllText(ThemeCssPath(), "/*" + new string('x', ThemeFiles.MaxBytes - 100) + "*/\n");
        Assert.True(ThemeFiles.Read(Root, Sel).Succeeded);
    }

    [Fact]
    public void A_file_without_read_permission_is_unreadable_without_exception_text()
    {
        if (OperatingSystem.IsWindows()) return; // POSIX modes only
        Write(Good);
        File.SetUnixFileMode(ThemeCssPath(), UnixFileMode.None);
        try
        {
            if (CanRead(ThemeCssPath())) return; // running as a user that bypasses file modes (root)
            AssertRefused(ThemeFiles.Read(Root, Sel), "unreadable");
        }
        finally { File.SetUnixFileMode(ThemeCssPath(), UnixFileMode.UserRead | UnixFileMode.UserWrite); }
    }

    static bool CanRead(string path)
    {
        try { using var s = File.OpenRead(path); return true; }
        catch (UnauthorizedAccessException) { return false; }
    }

    [Fact]
    public void A_file_symlink_is_refused_whether_it_escapes_or_stays_inside_and_its_target_is_not_read()
    {
        Directory.CreateDirectory(ThemeDir());
        var outsideFile = Path.Combine(Outside, "evil.css");
        File.WriteAllText(outsideFile, "body {\n"); // would be KARU608 if read
        if (!TryLink(ThemeCssPath(), outsideFile, false)) return;
        AssertRefused(ThemeFiles.Read(Root, Sel), "symbolic links are not allowed");

        File.Delete(ThemeCssPath());
        Write(Good, "real");
        Assert.True(TryLink(ThemeCssPath(), ThemeCssPath("real"), false));
        AssertRefused(ThemeFiles.Read(Root, Sel), "symbolic links are not allowed");
    }

    [Fact]
    public void A_dangling_file_symlink_is_a_link_not_a_missing_file()
    {
        Directory.CreateDirectory(ThemeDir());
        if (!TryLink(ThemeCssPath(), Path.Combine(Outside, "gone.css"), false)) return;
        AssertRefused(ThemeFiles.Read(Root, Sel), "symbolic links are not allowed");
    }

    [Fact]
    public void A_directory_symlink_for_the_theme_folder_or_for_themes_is_refused()
    {
        File.WriteAllText(Path.Combine(Outside, "theme.css"), Good);
        Directory.CreateDirectory(Path.Combine(Root, "themes"));
        if (!TryLink(ThemeDir(), Outside, true)) return;
        AssertRefused(ThemeFiles.Read(Root, Sel), "symbolic links are not allowed");
        Directory.Delete(ThemeDir());

        Directory.Delete(Path.Combine(Root, "themes"), true);
        Directory.CreateDirectory(Path.Combine(Outside, "brand"));
        File.WriteAllText(Path.Combine(Outside, "brand", "theme.css"), Good);
        Assert.True(TryLink(Path.Combine(Root, "themes"), Outside, true));
        AssertRefused(ThemeFiles.Read(Root, Sel), "symbolic links are not allowed");

        // Inside the model is no better: links are never followed.
        Directory.Delete(Path.Combine(Root, "themes"));
        Write(Good, "real");
        Assert.True(TryLink(ThemeDir(), ThemeDir("real"), true));
        AssertRefused(ThemeFiles.Read(Root, Sel), "symbolic links are not allowed");
    }

    [Fact]
    public void Replacing_a_valid_file_by_a_link_after_a_successful_read_is_refused_on_the_next_read()
    {
        Write(Good);
        Assert.True(ThemeFiles.Read(Root, Sel).Succeeded);

        var evil = Path.Combine(Outside, "evil.css");
        File.WriteAllText(evil, ":root {\n  --a: 2;\n}\n"); // valid CSS: only the link check can stop it
        File.Delete(ThemeCssPath());
        if (!TryLink(ThemeCssPath(), evil, false)) return;
        AssertRefused(ThemeFiles.Read(Root, Sel), "symbolic links are not allowed");

        // Replacing the whole folder by a link is caught the same way, then a regular file works again.
        File.Delete(ThemeCssPath());
        Directory.Delete(ThemeDir());
        Directory.CreateDirectory(Path.Combine(Outside, "d"));
        File.WriteAllText(Path.Combine(Outside, "d", "theme.css"), Good);
        Assert.True(TryLink(ThemeDir(), Path.Combine(Outside, "d"), true));
        AssertRefused(ThemeFiles.Read(Root, Sel), "symbolic links are not allowed");
        Directory.Delete(ThemeDir());
        Write(Good);
        Assert.True(ThemeFiles.Read(Root, Sel).Succeeded);
    }

    [Fact]
    public void The_model_root_itself_may_be_reached_through_a_link()
    {
        Write(Good);
        var via = Path.Combine(_base, "via");
        if (!TryLink(via, Root, true)) return;
        Assert.True(ThemeFiles.Read(via, Sel).Succeeded);
    }

    [Fact]
    public void Every_read_checks_again_so_valid_edits_show_and_invalid_ones_fail_closed()
    {
        Write(Good);
        Assert.Contains("#0b5cad", ThemeFiles.Read(Root, Sel).Theme!.Text);

        Write(":root {\n  --color-primary-600: #123456;\n}\n");
        Assert.Contains("#123456", ThemeFiles.Read(Root, Sel).Theme!.Text);

        Write(":root {\n  --a: 1;\n}\nbody {\n}\n");
        var bad = ThemeFiles.Read(Root, Sel);
        Assert.False(bad.Succeeded);
        var d = Assert.Single(bad.Diagnostics);
        Assert.Equal(("themes/brand/theme.css", 4, 1, Codes.ThemeCssLine), (d.File, d.Line, d.Col, d.Code));
        AssertNoLeak(d);

        File.Delete(ThemeCssPath());
        AssertRefused(ThemeFiles.Read(Root, Sel), "missing");

        Write(Good);
        Assert.True(ThemeFiles.Read(Root, Sel).Succeeded);
    }

    [Fact]
    public void Stylesheet_diagnostics_use_the_relative_path_and_no_absolute_host_path()
    {
        Write(":root {\n  --a: url(x);\n  color: red;\n");
        var r = ThemeFiles.Read(Root, Sel);
        Assert.Equal(3, r.Diagnostics.Count);
        Assert.All(r.Diagnostics, d => { Assert.Equal("themes/brand/theme.css", d.File); AssertNoLeak(d); });
        Assert.Equal([(1, 1), (2, 8), (3, 3)], r.Diagnostics.Select(d => (d.Line, d.Col)));
    }

    [Fact]
    public void Comparison_follows_the_platform_so_a_root_spelled_in_another_case_only_works_where_paths_are_case_insensitive()
    {
        Write(Good);
        var upper = Root.ToUpperInvariant();
        if (upper == Root) return;
        var insensitive = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
        var r = ThemeFiles.Read(upper, Sel);
        if (insensitive) Assert.True(r.Succeeded);
        else Assert.False(r.Succeeded); // a different directory on a case-sensitive file system: missing, not a containment bypass
    }

    // ---- bounded regular resources (D7 hardening): size cap boundary, empty/read-only files, FIFOs, sockets ----

    [Fact]
    public void The_size_cap_is_inclusive_exactly_MaxBytes_is_read_and_one_more_byte_is_refused()
    {
        const string head = ":root {\n  --a: 1;\n}\n/*";
        const string tail = "*/\n";
        string Sized(int bytes) => head + new string('x', bytes - head.Length - tail.Length) + tail;

        Write(Sized(ThemeFiles.MaxBytes));
        Assert.Equal(ThemeFiles.MaxBytes, new FileInfo(ThemeCssPath()).Length);
        var ok = ThemeFiles.Read(Root, Sel);
        Assert.True(ok.Succeeded);
        Assert.Equal(ThemeFiles.MaxBytes, ok.Theme!.Text.Length);

        Write(Sized(ThemeFiles.MaxBytes + 1));
        Assert.Equal(ThemeFiles.MaxBytes + 1, new FileInfo(ThemeCssPath()).Length);
        AssertRefused(ThemeFiles.Read(Root, Sel), "unreadable");
    }

    [Fact]
    public void An_empty_regular_file_and_a_readable_read_only_regular_file_are_valid_inputs()
    {
        Write("");
        var empty = ThemeFiles.Read(Root, Sel);
        Assert.True(empty.Succeeded);
        Assert.Equal("", empty.Theme!.Text);

        Write(Good);
        var path = ThemeCssPath();
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly); // Windows attribute; also clears write bits on Unix
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        try
        {
            var r = ThemeFiles.Read(Root, Sel);
            Assert.True(r.Succeeded);
            Assert.Equal(Good, r.Theme!.Text);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "mkfifo", SetLastError = true)]
    static extern int Mkfifo([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string path, uint mode);

    void MakeFifo(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var rc = Mkfifo(path, 0x180); // 0600
        Assert.True(rc == 0, "mkfifo failed with errno " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        Assert.Equal(FileAttributes.Normal, File.GetAttributes(path) & ~FileAttributes.Archive & FileAttributes.Normal); // no portable attribute marks a FIFO
    }

    /// <summary>Runs the read on a worker; a regression that blocks in open/read is released by opening the FIFO's write end so
    /// that no blocked thread outlives the test, then fails the test. Always joins the worker.</summary>
    ThemeReadResult ReadWithin5Seconds(string? fifoToRelease = null)
    {
        ThemeReadResult? result = null;
        Exception? error = null;
        var worker = new Thread(() => { try { result = ThemeFiles.Read(Root, Sel); } catch (Exception e) { error = e; } }) { IsBackground = true };
        worker.Start();
        if (!worker.Join(TimeSpan.FromSeconds(5)))
        {
            if (fifoToRelease != null)
            {
                // Opening both ends does not wait for a peer on the tested Unix platforms. A write-only
                // cleanup open could itself block if the worker stalled before opening the FIFO.
                try { using var writer = new FileStream(fifoToRelease, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            var joined = worker.Join(TimeSpan.FromSeconds(5));
            Assert.Fail("ThemeFiles.Read blocked on a non-regular file" + (joined ? " (released by the test)" : " (worker still blocked)"));
        }
        Assert.Null(error);
        return result!;
    }

    [Fact]
    public void A_FIFO_is_unreadable_without_blocking_then_a_regular_file_works_again()
    {
        if (OperatingSystem.IsWindows()) return; // Windows has no FIFOs in the file system
        Directory.CreateDirectory(ThemeDir());
        var path = ThemeCssPath();
        MakeFifo(path);
        try
        {
            AssertRefused(ReadWithin5Seconds(path), "unreadable");
            AssertRefused(ReadWithin5Seconds(path), "unreadable"); // every read checks again, nothing is cached
        }
        finally { File.Delete(path); }

        Write(Good);
        Assert.Equal(Good, ThemeFiles.Read(Root, Sel).Theme!.Text);
    }

    [Fact]
    public void Replacing_a_valid_file_by_a_FIFO_is_refused_on_the_next_read_and_restoring_a_regular_file_recovers()
    {
        if (OperatingSystem.IsWindows()) return;
        Write(Good);
        Assert.True(ThemeFiles.Read(Root, Sel).Succeeded);

        var path = ThemeCssPath();
        File.Delete(path);
        MakeFifo(path);
        try { AssertRefused(ReadWithin5Seconds(path), "unreadable"); }
        finally { File.Delete(path); }

        Write(":root {\n  --a: 2;\n}\n");
        var back = ThemeFiles.Read(Root, Sel);
        Assert.True(back.Succeeded);
        Assert.Contains("--a: 2", back.Theme!.Text);
    }

    [Fact]
    public void A_Unix_domain_socket_file_is_unreadable()
    {
        if (OperatingSystem.IsWindows()) return;
        // Socket paths are limited to about 100 bytes: bind in a short directory, then move the socket file into the model.
        var shortDir = Path.Combine(Path.GetTempPath(), "kt" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(shortDir);
        var sockPath = Path.Combine(shortDir, "s");
        try
        {
            using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Unspecified);
            socket.Bind(new System.Net.Sockets.UnixDomainSocketEndPoint(sockPath));
            Directory.CreateDirectory(ThemeDir());
            File.Move(sockPath, ThemeCssPath());
            AssertRefused(ReadWithin5Seconds(), "unreadable");
        }
        finally
        {
            try { Directory.Delete(shortDir, true); } catch (IOException) { }
            try { File.Delete(ThemeCssPath()); } catch (IOException) { }
        }
    }

    [Fact]
    public void Repeated_reads_of_regular_and_special_files_do_not_leak_handles()
    {
        if (!OperatingSystem.IsLinux()) return; // /proc/self/fd is the Linux handle inventory
        Write(Good);
        List<string> ThemeHandles()
        {
            var owned = new List<string>();
            // The GUID-bearing directory name is unique even when TMPDIR has symlinked ancestors.
            var marker = Path.DirectorySeparatorChar + Path.GetFileName(_base) + Path.DirectorySeparatorChar;
            foreach (var descriptor in Directory.GetFileSystemEntries("/proc/self/fd"))
            {
                string? target;
                try { target = new FileInfo(descriptor).LinkTarget; }
                catch (IOException) { continue; } // unrelated runtime descriptors may close while enumerating
                if (target?.Contains(marker, StringComparison.Ordinal) == true) owned.Add(target);
            }
            return owned;
        }
        Assert.Empty(ThemeHandles());
        using (var held = File.OpenRead(ThemeCssPath()))
            Assert.Single(ThemeHandles()); // positive control: the scan must detect a real open theme handle
        Assert.Empty(ThemeHandles());
        for (var i = 0; i < 200; i++) Assert.True(ThemeFiles.Read(Root, Sel).Succeeded);
        Assert.Empty(ThemeHandles());
        File.Delete(ThemeCssPath());
        MakeFifo(ThemeCssPath());
        try { for (var i = 0; i < 50; i++) AssertRefused(ReadWithin5Seconds(ThemeCssPath()), "unreadable"); }
        finally { File.Delete(ThemeCssPath()); }
        Assert.Empty(ThemeHandles()); // exact ownership check, unaffected by handles opened by parallel tests
    }

    [Fact]
    public void The_macOS_getattrlist_options_parameter_matches_the_native_unsigned_long_ABI()
    {
        var native = typeof(ThemeFiles).Assembly.GetType("Karu.Model.Themes.ThemeFileKind")!
            .GetMethod("GetAttrList", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        Assert.Equal(typeof(nuint), native.GetParameters()[^1].ParameterType);
    }

    [Fact]
    public void The_platform_file_kind_check_tells_devices_from_regular_files_and_missing_files()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return; // the Unix classifier is only used there
        var kind = typeof(ThemeFiles).Assembly.GetType("Karu.Model.Themes.ThemeFileKind")!.GetMethod("Of")!;
        string Of(string path) => kind.Invoke(null, [path])!.ToString()!;
        Write(Good);
        Assert.Equal("Regular", Of(ThemeCssPath()));
        Assert.Equal("NotRegular", Of("/dev/null")); // a character device: seekable, so CanSeek would not have caught it
        Assert.Equal("NotRegular", Of(ThemeDir()));
        Assert.Equal("Missing", Of(Path.Combine(ThemeDir(), "nope.css")));
    }
}
