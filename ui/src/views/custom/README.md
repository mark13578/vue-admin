# 客製頁面

客製功能的前端頁面放在這裡（`views/custom/<模組名>/`），API 呼叫放在 `src/api/custom/`。
不需要修改任何核心檔案：選單的「元件路徑」填 `custom/<模組名>/index`，頁面就會被自動找到。
新增或修改頁面後需要重新建置前端（`npm run build`），再把 `dist` 放進伺服器的 `wwwroot`（或重新跑安裝包建置）。
範例見 `sample/`，完整說明見 `docs/extensions.md`。
