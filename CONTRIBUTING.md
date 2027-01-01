# Contributing

Bug reports, ideas and pull requests are welcome. By sending code, you agree that it can be used in TaskAlert under the terms in [LEGAL.md](LEGAL.md).

- **Bugs:** open an issue with the bug report form. Leave out anything private, such as session and task names
- **Security problems:** report them privately, see [SECURITY.md](SECURITY.md#report-a-problem)
- **Code:** run `build.ps1` before you send a pull request, and `node tools/test-deck.js` if you changed the deck plugin. GitHub runs both again

A few rules keep the app what it is:

- It never goes online: no telemetry, no update checks. The build fails if networking code turns up
- It only reads Claude's and ChatGPT's files, and never changes them. The one thing it opens in either app is what you asked for
- It builds with the C# compiler that comes with Windows (C# 5, .NET Framework 4.8), with no packages to download
- Green means done and never moves. When it can't be sure, a pet stays yellow
- Test logs hold made-up sessions and tasks only, never real ones
- Nothing is added around a pet, such as marks or badges. Only its own shape and face move
