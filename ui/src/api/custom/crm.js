import request from '@/utils/request'

// 客戶管理（擴充模組 MarkKe.Sample.Crm 提供的 API）
export const listCustomer = (query) => request({ url: '/crm/customer/list', method: 'get', params: query })
export const getCustomer = (id) => request({ url: '/crm/customer/' + id, method: 'get' })
export const addCustomer = (data) => request({ url: '/crm/customer', method: 'post', data })
export const updateCustomer = (data) => request({ url: '/crm/customer', method: 'put', data })
export const delCustomer = (ids) => request({ url: '/crm/customer/' + ids, method: 'delete' })
