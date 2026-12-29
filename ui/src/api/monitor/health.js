import request from '@/utils/request'

// 獲取健康狀態（資料庫、快取…）
export function getHealth() {
  return request({
    url: '/monitor/health',
    method: 'get'
  })
}
