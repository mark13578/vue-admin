import request from '@/utils/request'

// 查詢目前租戶的登入原則（含系統預設值，供「恢復預設」使用）
export function getLoginPolicy() {
  return request({ url: '/system/loginPolicy', method: 'get' })
}

// 儲存目前租戶的登入原則
export function saveLoginPolicy(data) {
  return request({ url: '/system/loginPolicy', method: 'put', data })
}
