import request from '@/utils/request'

// 登入方法
export function login(username, password, code, uuid, tenantCode) {
  const data = {
    username,
    password,
    code,
    uuid,
    tenantCode
  }
  return request({
    url: '/login',
    headers: {
      isToken: false,
      repeatSubmit: false
    },
    method: 'post',
    data: data
  })
}

// 註冊方法
export function register(data) {
  return request({
    url: '/register',
    headers: {
      isToken: false
    },
    method: 'post',
    data: data
  })
}

// 獲取使用者詳細資訊
export function getInfo() {
  return request({
    url: '/getInfo',
    method: 'get'
  })
}

// 解鎖螢幕
export function unlockScreen(password) {
  return request({
    url: '/unlockscreen',
    method: 'post',
    data: { password }
  })
}

// 退出方法
export function logout() {
  return request({
    url: '/logout',
    method: 'post'
  })
}

// 獲取驗證碼
export function getCodeImg(tenantCode) {
  return request({
    url: '/captchaImage',
    params: { tenantCode: (tenantCode || '').trim() || undefined },
    headers: {
      isToken: false
    },
    method: 'get',
    timeout: 20000
  })
}