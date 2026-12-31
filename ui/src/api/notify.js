import request from '@/utils/request'

// 通知中心（MarkKe.Notify 模組）
export const listChannel = () => request({ url: '/notify/channel/list', method: 'get' })
export const saveChannel = (type, data) => request({ url: '/notify/channel/' + type, method: 'put', data })
export const testChannel = (type) => request({ url: '/notify/channel/' + type + '/test', method: 'post' })

export const listTemplate = (query) => request({ url: '/notify/template/list', method: 'get', params: query })
export const templateOptions = () => request({ url: '/notify/template/optionselect', method: 'get' })
export const getTemplate = (id) => request({ url: '/notify/template/' + id, method: 'get' })
export const addTemplate = (data) => request({ url: '/notify/template', method: 'post', data })
export const updateTemplate = (data) => request({ url: '/notify/template', method: 'put', data })
export const delTemplate = (ids) => request({ url: '/notify/template/' + ids, method: 'delete' })

export const listRule = (query) => request({ url: '/notify/rule/list', method: 'get', params: query })
export const listEvents = () => request({ url: '/notify/rule/events', method: 'get' })
export const getRule = (id) => request({ url: '/notify/rule/' + id, method: 'get' })
export const addRule = (data) => request({ url: '/notify/rule', method: 'post', data })
export const updateRule = (data) => request({ url: '/notify/rule', method: 'put', data })
export const delRule = (ids) => request({ url: '/notify/rule/' + ids, method: 'delete' })

export const listNotifyLog = (query) => request({ url: '/notify/log/list', method: 'get', params: query })
export const cleanNotifyLog = () => request({ url: '/notify/log/clean', method: 'delete' })

export const listInbox = (query) => request({ url: '/notify/inbox/list', method: 'get', params: query })
export const inboxUnread = () => request({ url: '/notify/inbox/unreadCount', method: 'get' })
export const readInbox = (id) => request({ url: '/notify/inbox/read/' + id, method: 'put' })
export const readAllInbox = () => request({ url: '/notify/inbox/readAll', method: 'put' })
export const delInbox = (ids) => request({ url: '/notify/inbox/' + ids, method: 'delete' })

export const myBindings = () => request({ url: '/notify/binding', method: 'get' })
export const createBindCode = (channel) => request({ url: '/notify/binding/code/' + channel, method: 'post' })
export const unbind = (channel) => request({ url: '/notify/binding/' + channel, method: 'delete' })
