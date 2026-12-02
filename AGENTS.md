# Terror of Sky 提交规则

- 主分支（当前为 `master`，改名为 `main` 后同样适用）每次提交都要升级一个版本号。默认递增补丁版本，例如 `0.10.0` → `0.10.1`。用户指定版本时按指定版本执行。
- 在同一次提交中同步 `server/package.json` 的 `version`、`server/package-lock.json` 的顶层 `version` 和 `packages[""].version`。提交前确认三个值一致。
