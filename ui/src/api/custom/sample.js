import request from '@/utils/request'

// 範例模組：呼叫擴充模組提供的 API（/sample/hello）
export function sayHello() {
  return request({ url: '/sample/hello', method: 'get' })
}
