## 这个 PR 做了什么

<!-- 一句话说清；如果有对应 Issue 请写 "closes #123" -->

## 为什么

<!-- 现象 / 需求 / 不改会怎样。这段比代码更能省 review 时间 -->

## 怎么验的

<!-- 贴命令与结果：dotnet test、--animetest、截图对比等 -->

- [ ] `dotnet build -c Release` 0 警告（CI 用 -warnaserror）
- [ ] `dotnet test tests/LaunchDeck.Tests` 全绿
- [ ] 涉及界面/动效：附改前改后截图
- [ ] 改了 `DesignTokens.cs` / `LayoutSpec.cs` / `LayoutLimits.cs` → 同步改了 `DESIGN.md`
- [ ] 改了用户可见文案 → `Lang.zh.xaml` 与 `Lang.en.xaml` 都加了，key 一致
- [ ] 没有把调试开关 / 临时日志带进 Release 路径
- [ ] 没有改 `csproj` 的 `<Version>`（发版由维护者统一改）
