import router from './router'
import { ElMessage } from 'element-plus'
import NProgress from 'nprogress'
import 'nprogress/nprogress.css'
import { getToken } from '@/utils/auth'
import { isHttp, isPathMatch } from '@/utils/validate'
import { isRelogin } from '@/utils/request'
import useUserStore from '@/store/modules/user'
import useLockStore from '@/store/modules/lock'
import useSettingsStore from '@/store/modules/settings'
import usePermissionStore from '@/store/modules/permission'

NProgress.configure({ showSpinner: false })

const whiteList = ['/login', '/register']

const isWhiteList = (path) => {
  return whiteList.some(pattern => isPathMatch(pattern, path))
}

router.beforeEach(async (to, from) => {
  NProgress.start()
  if (getToken()) {
    to.meta.title && useSettingsStore().setTitle(to.meta.title)
    const isLock = useLockStore().isLock
    if (to.path === '/login') {
      NProgress.done()
      return { path: '/' }
    }
    if (isWhiteList(to.path)) {
      return true
    }
    if (isLock && to.path !== '/lock') {
      NProgress.done()
      return { path: '/lock' }
    }
    if (!isLock && to.path === '/lock') {
      NProgress.done()
      return { path: '/' }
    }
    if (useUserStore().roles.length === 0) {
      isRelogin.show = true
      try {
        // 拉取user_info資訊
        await useUserStore().getInfo()
        isRelogin.show = false
        // 根據roles許可權生成可訪問的路由
        const accessRoutes = await usePermissionStore().generateRoutes()
        accessRoutes.forEach(route => {
          if (!isHttp(route.path)) {
            router.addRoute(route)
          }
        })
        // 重新導航到目標路由，確保動態路由已註冊
        if (useUserStore().pwdChangeRequired && !to.path.startsWith('/user/profile')) {
          return { name: 'Profile', params: { activeTab: 'resetPwd' }, replace: true }
        }
        return { ...to, replace: true }
      } catch (err) {
        await useUserStore().logOut()
        ElMessage.error(err)
        return { path: '/' }
      }
    }
    // 登入原則要求先改密碼：改完之前只能待在個人中心
    if (useUserStore().pwdChangeRequired && !to.path.startsWith('/user/profile')) {
      NProgress.done()
      return { name: 'Profile', params: { activeTab: 'resetPwd' } }
    }
    return true
  } else {
    // 沒有token
    if (isWhiteList(to.path)) {
      // 在免登入白名單，直接進入
      return true
    }
    NProgress.done()
    return `/login?redirect=${to.fullPath}` // 否則全部重定向到登入頁
  }
})

router.afterEach(() => {
  NProgress.done()
})
