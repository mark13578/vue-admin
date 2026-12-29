export default {
  /**
   * 網頁標題
   */
  title: import.meta.env.VITE_APP_TITLE,

  /**
   * 側邊欄主題 深色主題theme-dark，淺色主題theme-light
   */
  sideTheme: 'theme-dark',

  /**
   * 是否系統佈局配置
   */
  showSettings: true,

  /**
   * 選單導航模式 1、純左側 2、混合（左側+頂部） 3、純頂部
   */
  navType: 1,

  /**
   * 是否顯示 tagsView
   */
  tagsView: true,

  /**
   * 持久化標籤頁
   */
  tagsViewPersist: false,

  /**
   * 顯示頁籤圖示
   */
  tagsIcon: false,

  /**
   * 標籤頁樣式：card 卡片（預設）、chrome 谷歌瀏覽器風格
   */
  tagsViewStyle: 'card',

  /**
   * 是否固定頭部
   */
  fixedHeader: true,

  /**
   * 是否顯示logo
   */
  sidebarLogo: true,

  /**
   * 是否顯示動態標題
   */
  dynamicTitle: false,

  /**
   * 是否顯示底部版權
   */
  footerVisible: false,

  /**
   * 底部版權文本內容
   */
  footerContent: 'Copyright © 2018-2026 MarkKe. All Rights Reserved.'
}

