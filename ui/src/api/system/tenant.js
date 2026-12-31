import request from '@/utils/request'

// 多租戶是否啟用
export function getTenantStatus() {
  return request({ url: '/system/tenant/status', method: 'get' })
}

// 查詢租戶列表
export function listTenant(query) {
  return request({ url: '/system/tenant/list', method: 'get', params: query })
}

// 查詢租戶詳細
export function getTenant(tenantId) {
  return request({ url: '/system/tenant/' + tenantId, method: 'get' })
}

// 新增租戶（同時建立第一位管理員）
export function addTenant(data) {
  return request({ url: '/system/tenant', method: 'post', data })
}

// 修改租戶（名稱、到期時間、備註）
export function updateTenant(data) {
  return request({ url: '/system/tenant', method: 'put', data })
}

// 啟用／停用租戶
export function changeTenantStatus(tenantId, status) {
  return request({ url: '/system/tenant/changeStatus', method: 'put', data: { tenantId, status } })
}

// 重設租戶內某位使用者的密碼
export function resetTenantPwd(tenantId, userName, password) {
  return request({ url: '/system/tenant/resetPwd', method: 'put', data: { tenantId, userName, password } })
}

// 平台超級管理員進入租戶（之後看到、改到的是該租戶的資料）
export function enterTenant(tenantId) {
  return request({ url: '/system/tenant/enter/' + tenantId, method: 'post' })
}

// 離開目前進入的租戶
export function leaveTenant() {
  return request({ url: '/system/tenant/leave', method: 'post' })
}

// 刪除租戶（含所有資料，只能刪除已停用的租戶）
export function delTenant(tenantId) {
  return request({ url: '/system/tenant/' + tenantId, method: 'delete' })
}

// 替租戶的專屬資料庫補上新版新增的資料表與欄位
export function upgradeTenantDb(tenantId) {
  return request({ url: '/system/tenant/' + tenantId + '/upgrade', method: 'post' })
}
