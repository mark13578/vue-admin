import router from '@/router'
import cache from '@/plugins/cache'
import { login, logout, getInfo } from '@/api/login'
import { getToken, setToken, removeToken } from '@/utils/auth'
import { isHttp, isEmpty } from "@/utils/validate"
import useLockStore from '@/store/modules/lock'
import defAva from '@/assets/images/profile.jpg'

const useUserStore = defineStore(
  'user',
  {
    state: () => ({
      token: getToken(),
      id: '',
      name: '',
      nickName: '',
      avatar: '',
      roles: [],
      permissions: [],
      pwdChangeRequired: false, // 登入原則要求先改密碼（初始密碼或密碼過期）
      actingTenant: null // 平台管理員目前進入的租戶，沒有則為 null
    }),
    actions: {
      // 登入
      login(userInfo) {
        const username = userInfo.username.trim()
        const password = userInfo.password
        const code = userInfo.code
        const uuid = userInfo.uuid
        const tenantCode = (userInfo.tenantCode || "").trim()
        return new Promise((resolve, reject) => {
          login(username, password, code, uuid, tenantCode).then(res => {
            setToken(res.token)
            this.token = res.token
            this.pwdChangeRequired = res.pwdChangeRequired === true
            useLockStore().unlockScreen()
            resolve(res)
          }).catch(error => {
            reject(error)
          })
        })
      },
      // 獲取使用者資訊
      getInfo() {
        return new Promise((resolve, reject) => {
          getInfo().then(res => {
            const user = res.user
            let avatar = user.avatar || ""
            if (!isHttp(avatar)) {
              avatar = (isEmpty(avatar)) ? defAva : import.meta.env.VITE_APP_BASE_API + avatar
            }
            if (res.roles && res.roles.length > 0) { // 驗證返回的roles是否是一個非空陣列
              this.roles = res.roles
              this.permissions = res.permissions
            } else {
              this.roles = ['ROLE_DEFAULT']
            }
            this.actingTenant = res.actingTenant || null
            this.id = user.userId
            this.name = user.userName
            this.nickName = user.nickName
            this.avatar = avatar
            this.pwdChangeRequired = res.pwdChangeRequired === true
            resolve(res)
          }).catch(error => {
            reject(error)
          })
        })
      },
      // 退出系統
      logOut() {
        return new Promise((resolve, reject) => {
          logout(this.token).then(() => {
            this.token = ''
            this.roles = []
            this.pwdChangeRequired = false
            this.permissions = []
            removeToken()
            resolve()
          }).catch(error => {
            reject(error)
          })
        })
      }
    }
  })

export default useUserStore
