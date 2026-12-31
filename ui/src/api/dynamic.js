import request from '@/utils/request'

// 設計器
export function listForms(query) { return request({ url: '/dyn/form/list', method: 'get', params: query }) }
export function publishedForms() { return request({ url: '/dyn/form/published', method: 'get' }) }
export function getForm(id) { return request({ url: '/dyn/form/' + id, method: 'get' }) }
export function saveForm(data) { return request({ url: '/dyn/form', method: 'post', data }) }
export function validateForm(data) { return request({ url: '/dyn/form/validate', method: 'post', data }) }
export function publishForm(id) { return request({ url: `/dyn/form/${id}/publish`, method: 'post' }) }
export function exportForm(id) { return request({ url: `/dyn/form/${id}/export`, method: 'get' }) }
export function delForm(id, dropData) { return request({ url: `/dyn/form/${id}`, method: 'delete', params: { dropData } }) }

// 執行期資料
export const dyn = code => ({
  meta: () => request({ url: `/dyn/data/${code}/meta`, method: 'get' }),
  list: query => request({ url: `/dyn/data/${code}/list`, method: 'get', params: query }),
  get: id => request({ url: `/dyn/data/${code}/${id}`, method: 'get' }),
  add: data => request({ url: `/dyn/data/${code}`, method: 'post', data }),
  update: (id, data) => request({ url: `/dyn/data/${code}/${id}`, method: 'put', data }),
  remove: ids => request({ url: `/dyn/data/${code}/${ids}`, method: 'delete' }),
  submit: id => request({ url: `/dyn/data/${code}/${id}/submit`, method: 'post' }),
  action: (id, key) => request({ url: `/dyn/data/${code}/${id}/action/${key}`, method: 'post' })
})

// 關聯欄位的選項
export const refDict = type => request({ url: `/dyn/ref/dict/${encodeURIComponent(type)}`, method: 'get' })
export const refUser = keyword => request({ url: '/dyn/ref/user', method: 'get', params: { keyword } })
export const refDept = () => request({ url: '/dyn/ref/dept', method: 'get' })

// 簽核關卡的欄位權限
export const taskForms = workflowCode => request({ url: `/dyn/task/forms/${encodeURIComponent(workflowCode)}`, method: 'get' })
export const instanceForm = instanceId => request({ url: `/dyn/task/instance/${instanceId}`, method: 'get' })
export const saveTaskForm = (taskId, data) => request({ url: `/dyn/task/${taskId}`, method: 'put', data })
export const formChanges = (code, id) => request({ url: `/dyn/data/${code}/${id}/changes`, method: 'get' })
