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

// 刪除租戶（含所有資料，只能刪除已停用的租戶）
export function delTenant(tenantId) {
  return request({ url: '/system/tenant/' + tenantId, method: 'delete' })
}
