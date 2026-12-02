using System.Text.RegularExpressions;
namespace Rhyolite.Core;

/// Luau words, tokens and the quick check used by the script editor (same rules as the web editor).
public static class Luau {
    public static readonly HashSet<string> KwCtrl = new("if then else elseif end for in while do repeat until return break continue".Split(' '));
    public static readonly HashSet<string> KwOther = new("and or not local function nil true false".Split(' '));
    public static readonly HashSet<string> KwSoft = new() { "export", "type", "typeof" };
    public static readonly HashSet<string> Globals = new(("print warn error pcall xpcall require typeof type tostring tonumber pairs ipairs next select unpack " +
        "setmetatable getmetatable rawget rawset rawequal rawlen assert newproxy collectgarbage gcinfo tick time wait spawn delay elapsedTime " +
        "game workspace Workspace script shared _G plugin Instance Vector3 Vector2 Vector3int16 Vector2int16 CFrame Color3 UDim UDim2 Enum Ray " +
        "TweenInfo BrickColor NumberSequence NumberSequenceKeypoint ColorSequence ColorSequenceKeypoint NumberRange Region3 Rect Random DateTime " +
        "PhysicalProperties Font Axes Faces PathWaypoint OverlapParams RaycastParams SharedTable Content " +
        "math string table task coroutine os debug utf8 bit32 buffer " +
        "getgenv getrenv getsenv getreg getgc getinstances getnilinstances loadstring hookfunction hookmetamethod getnamecallmethod " +
        "newcclosure checkcaller islclosure iscclosure setclipboard fireclickdetector firetouchinterest fireproximityprompt firesignal " +
        "getconnections request http_request syn identifyexecutor getexecutorname writefile readfile appendfile isfile isfolder makefolder " +
        "listfiles delfile delfolder gethui cloneref Drawing setfpscap getfpscap getcustomasset queue_on_teleport setfenv getfenv " +
        "getrawmetatable setrawmetatable setreadonly isreadonly getscriptbytecode decompile getcallingscript getthreadidentity setthreadidentity").Split(' '));
    public static readonly Dictionary<string, string[]> Libs = new() {
        ["math"] = "abs acos asin atan atan2 ceil clamp cos cosh deg exp floor fmod frexp huge ldexp log log10 lerp max min modf noise pi pow rad random randomseed round sign sin sinh sqrt tan tanh".Split(' '),
        ["string"] = "byte char find format gmatch gsub len lower match pack packsize rep reverse split sub unpack upper".Split(' '),
        ["table"] = "clear clone concat create find freeze insert isfrozen maxn move pack remove sort unpack".Split(' '),
        ["task"] = "spawn defer delay wait cancel synchronize desynchronize".Split(' '),
        ["coroutine"] = "close create isyieldable resume running status wrap yield".Split(' '),
        ["os"] = "clock date difftime time".Split(' '),
        ["debug"] = "info traceback profilebegin profileend getinfo".Split(' '),
        ["utf8"] = "char charpattern codepoint codes len offset".Split(' '),
        ["bit32"] = "arshift band bnot bor btest bxor extract lrotate lshift replace rrotate rshift countlz countrz".Split(' '),
        ["buffer"] = "create fromstring tostring len copy fill readu8 writeu8 readi32 writei32 readf32 writef32 readstring writestring".Split(' '),
        ["Instance"] = ["new", "fromExisting"], ["Vector3"] = "new zero one xAxis yAxis zAxis FromNormalId FromAxis".Split(' '),
        ["Vector2"] = ["new", "zero", "one", "xAxis", "yAxis"], ["CFrame"] = "new lookAt fromEulerAnglesXYZ fromEulerAnglesYXZ Angles fromOrientation fromAxisAngle fromMatrix identity".Split(' '),
        ["Color3"] = ["new", "fromRGB", "fromHSV", "fromHex"], ["UDim2"] = ["new", "fromScale", "fromOffset"], ["UDim"] = ["new"], ["TweenInfo"] = ["new"],
        ["Enum"] = "KeyCode UserInputType UserInputState Material EasingStyle EasingDirection HumanoidStateType Font PartType SurfaceType RaycastFilterType ZIndexBehavior ScaleType TextXAlignment TextYAlignment AutomaticSize SortOrder FillDirection HorizontalAlignment VerticalAlignment CameraType".Split(' '),
        ["Drawing"] = ["new", "Fonts"],
    };
    public static readonly string[] Methods = ("GetService FindFirstChild WaitForChild FindFirstChildOfClass FindFirstChildWhichIsA FindFirstAncestor FindFirstAncestorOfClass " +
        "FindFirstAncestorWhichIsA GetChildren GetDescendants IsA IsDescendantOf IsAncestorOf Destroy Clone ClearAllChildren GetFullName " +
        "Connect Once Wait Disconnect Fire FireServer FireClient FireAllClients InvokeServer GetAttribute SetAttribute GetAttributes " +
        "GetPropertyChangedSignal HttpGet HttpGetAsync HttpPost JSONEncode JSONDecode GenerateGUID RequestAsync Create Play Pause Cancel Stop " +
        "MoveTo PivotTo GetPivot SetPrimaryPartCFrame GetPrimaryPartCFrame BreakJoints TakeDamage LoadAnimation ChangeState GetState " +
        "Raycast GetPartBoundsInBox GetPartsInPart Lerp ToWorldSpace ToObjectSpace PointToWorldSpace PointToObjectSpace Inverse " +
        "Dot Cross Kick GetPlayers GetPlayerFromCharacter GetMouse IsKeyDown GetMouseLocation SendKeyEvent SendMouseButtonEvent " +
        "SendMouseMoveEvent Teleport TeleportToPlaceInstance BindToRenderStep UnbindFromRenderStep IsStudio IsClient IsServer").Split(' ');
    public static readonly string[] Services = ("Players Workspace ReplicatedStorage RunService UserInputService TweenService HttpService Lighting StarterGui CoreGui " +
        "TeleportService MarketplaceService VirtualInputManager VirtualUser CollectionService Debris SoundService TextChatService " +
        "ContextActionService GuiService PathfindingService ProximityPromptService Teams ReplicatedFirst StarterPlayer StarterPack " +
        "LogService Stats ContentProvider GroupService BadgeService PhysicsService InsertService Chat").Split(' ');
    public static readonly string[] Members = "Name Parent ClassName Position Size CFrame Character Humanoid HumanoidRootPart LocalPlayer WalkSpeed JumpPower Health MaxHealth Value Text Visible Enabled Transparency Anchored CanCollide Color Material Velocity AssemblyLinearVelocity PlayerGui Backpack Team UserId DisplayName Magnitude Unit X Y Z".Split(' ');

    public sealed record Tok(string T, int S, int E, string V, int Line, bool Open = false);
    public sealed record Diag(int S, int E, int Line, string Msg, string Sev, string From);

    static readonly Regex Num = new(@"^(0[xX][0-9a-fA-F_]*|0[bB][01_]*|(\d[\d_]*\.?[\d_]*|\.\d[\d_]*)([eE][+-]?\d+)?)", RegexOptions.Compiled);
    static readonly HashSet<string> Two = new() { "..", "==", "~=", "<=", ">=", "//", "->", "::", "+=", "-=", "*=", "/=", "%=", "^=", "!=", "&&", "||" };

    public static List<Tok> Lex(string src) {
        var o = new List<Tok>(); int i = 0, line = 1, n = src.Length;
        void Push(string t, int s, int e) => o.Add(new Tok(t, s, e, src[s..e], line));
        (int lv, int start)? LongBracket(int at) {
            if (at >= n || src[at] != '[') return null; int j = at + 1, lv = 0;
            while (j < n && src[j] == '=') { lv++; j++; }
            return j < n && src[j] == '[' ? (lv, j + 1) : null;
        }
        Tok? Long(int s, int from, string kind) {
            var lb = LongBracket(from); if (lb == null) return null;
            var close = "]" + new string('=', lb.Value.lv) + "]"; int k = src.IndexOf(close, lb.Value.start, StringComparison.Ordinal);
            int end = k < 0 ? n : k + close.Length, startLine = line;
            for (int j = s; j < end; j++) if (src[j] == '\n') line++;
            return new Tok(kind, s, end, src[s..end], startLine, k < 0);
        }
        while (i < n) {
            char c = src[i]; int s = i;
            if (c == '\n') { i++; Push("ws", s, i); line++; continue; }
            if (c is ' ' or '\t' or '\r') { while (i < n && src[i] is ' ' or '\t' or '\r') i++; Push("ws", s, i); continue; }
            if (c == '-' && i + 1 < n && src[i + 1] == '-') {
                if (Long(s, i + 2, "com") is { } lc) { o.Add(lc); i = lc.E; continue; }
                while (i < n && src[i] != '\n') i++; Push("com", s, i); continue;
            }
            if (c == '[' && Long(s, i, "str") is { } ls) { o.Add(ls); i = ls.E; continue; }
            if (c is '"' or '\'' or '`') {
                i++; bool open = true;
                while (i < n) {
                    if (src[i] == '\\') { i += 2; continue; }
                    if (src[i] == c) { i++; open = false; break; }
                    if (src[i] == '\n') break;
                    i++;
                }
                i = Math.Min(i, n); o.Add(new Tok("str", s, i, src[s..i], line, open)); continue;
            }
            if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < n && char.IsAsciiDigit(src[i + 1]))) {
                var m = Num.Match(src.Substring(i, Math.Min(80, n - i)));
                i += m.Success && m.Length > 0 ? m.Length : 1; Push("num", s, i); continue;
            }
            if (char.IsAsciiLetter(c) || c == '_') {
                while (i < n && (char.IsAsciiLetterOrDigit(src[i]) || src[i] == '_')) i++;
                var v = src[s..i]; Push(KwCtrl.Contains(v) || KwOther.Contains(v) ? "kw" : "name", s, i); continue;
            }
            string three = src.Substring(i, Math.Min(3, n - i)), two = src.Substring(i, Math.Min(2, n - i));
            if (three is "..." or "..=") { i += 3; Push("op", s, i); continue; }
            if (Two.Contains(two)) { i += 2; Push("op", s, i); continue; }
            i++; Push("op", s, i);
        }
        return o;
    }

    sealed class Open { public string K = ""; public Tok Tok = null!; public bool Cond; }
    static readonly HashSet<string> Stmt = new() { "local", "return", "if", "for", "while", "repeat", "end", "else", "elseif", "break", "continue", "until" };
    static readonly Dictionary<string, string> Closer = new() { ["("] = ")", ["["] = "]", ["{"] = "}" };

    /// structure and common mistakes, while typing
    public static List<Diag> Check(string src) {
        var toks = Lex(src).Where(t => t.T != "ws").ToList();
        var d = new List<Diag>(); var stack = new List<Open>();
        void Err(Tok t, string msg, string sev = "error") { if (d.Count < 60) d.Add(new Diag(t.S, Math.Max(t.E, t.S + 1), t.Line, msg, sev, "check")); }
        foreach (var t in toks) {
            if (t.T is "str" or "com" && t.Open) { Err(t, t.T == "str" ? "This string is never closed" : "This comment is never closed (missing ]])"); continue; }
            if (t.T is "com" or "str" or "num" or "name") continue;
            var top = stack.Count > 0 ? stack[^1] : null;
            if (t.T == "kw") {
                var v = t.V;
                if (top is { Cond: true } && Stmt.Contains(v)) {
                    Err(top.Tok, top.K == "if" ? "'then' is missing after this if's condition" : "'do' is missing after this " + top.K + " loop's header");
                    top.Cond = false;
                }
                switch (v) {
                    case "function": stack.Add(new Open { K = "function", Tok = t }); break;
                    case "if": stack.Add(new Open { K = "if", Tok = t, Cond = true }); break;
                    case "then": if (top is { K: "if", Cond: true }) top.Cond = false; else Err(t, "'then' without an 'if' or 'elseif' before it"); break;
                    case "elseif": if (top is { K: "if" }) top.Cond = true; else Err(t, "'elseif' without an 'if'"); break;
                    case "else": if (top is not { K: "if" }) Err(t, "'else' without an 'if'"); break;
                    case "for": case "while": stack.Add(new Open { K = v, Tok = t, Cond = true }); break;
                    case "do": if (top is { K: "for" or "while", Cond: true }) top.Cond = false; else stack.Add(new Open { K = "do", Tok = t }); break;
                    case "repeat": stack.Add(new Open { K = "repeat", Tok = t }); break;
                    case "until": if (top is { K: "repeat" }) stack.RemoveAt(stack.Count - 1); else Err(t, "'until' without a 'repeat'"); break;
                    case "end":
                        if (top == null) Err(t, "This 'end' has nothing to close (one 'end' too many)");
                        else if (Closer.TryGetValue(top.K, out var cl)) Err(t, $"'{cl}' expected (to close '{top.K}' at line {top.Tok.Line}) before 'end'");
                        else if (top.K == "repeat") { Err(t, $"'until' expected to close 'repeat' at line {top.Tok.Line}, got 'end'"); stack.RemoveAt(stack.Count - 1); }
                        else stack.RemoveAt(stack.Count - 1);
                        break;
                }
                continue;
            }
            var o = t.V;
            if (o is "(" or "[" or "{") { stack.Add(new Open { K = o, Tok = t }); continue; }
            if (o is ")" or "]" or "}") {
                if (top != null && Closer.TryGetValue(top.K, out var c1) && c1 == o) stack.RemoveAt(stack.Count - 1);
                else if (top != null && Closer.TryGetValue(top.K, out var c2)) Err(t, $"Expected '{c2}' (to close '{top.K}' at line {top.Tok.Line}), got '{o}'");
                else if (top != null) Err(t, $"Unexpected '{o}': 'end' expected to close '{top.K}' at line {top.Tok.Line}");
                else Err(t, $"Unexpected '{o}' (nothing to close)");
                continue;
            }
            if (o == "!=") Err(t, "Luau uses ~= for 'not equal'");
            else if (o == "&&") Err(t, "Luau uses 'and' instead of &&");
            else if (o == "||") Err(t, "Luau uses 'or' instead of ||");
            else if (o == "!") Err(t, "Luau uses 'not' instead of !");
            else if (o == "=" && top is { K: "if", Cond: true }) Err(t, "Use == to compare (= is for setting a value)");
            else if (o is "@" or "$" or "?") Err(t, $"Unexpected '{o}'");
        }
        for (int k = stack.Count - 1; k >= 0; k--) {
            var b = stack[k];
            Err(b.Tok, Closer.TryGetValue(b.K, out var cl) ? $"'{cl}' expected to close this '{b.K}'" : b.K == "repeat" ? "'until' expected to close this 'repeat'" : $"'end' expected to close this '{b.K}' (line {b.Tok.Line})");
        }
        return d;
    }
}
