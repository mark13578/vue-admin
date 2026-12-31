import request from '@/utils/request'

// 部落格（擴充模組 MarkKe.Blog 提供的 API）
export const blogInfo = () => request({ url: '/blogadmin/article/info', method: 'get' })
export const listArticle = (query) => request({ url: '/blogadmin/article/list', method: 'get', params: query })
export const getArticle = (id) => request({ url: '/blogadmin/article/' + id, method: 'get' })
export const addArticle = (data) => request({ url: '/blogadmin/article', method: 'post', data })
export const updateArticle = (data) => request({ url: '/blogadmin/article', method: 'put', data })
export const delArticle = (ids) => request({ url: '/blogadmin/article/' + ids, method: 'delete' })
export const previewArticle = (content) => request({ url: '/blogadmin/article/preview', method: 'post', data: { content } })

export const listCategory = (query) => request({ url: '/blogadmin/category/list', method: 'get', params: query })
export const categoryOptions = () => request({ url: '/blogadmin/category/optionselect', method: 'get' })
export const addCategory = (data) => request({ url: '/blogadmin/category', method: 'post', data })
export const updateCategory = (data) => request({ url: '/blogadmin/category', method: 'put', data })
export const delCategory = (ids) => request({ url: '/blogadmin/category/' + ids, method: 'delete' })

export const listTag = (query) => request({ url: '/blogadmin/tag/list', method: 'get', params: query })
export const tagOptions = () => request({ url: '/blogadmin/tag/optionselect', method: 'get' })
export const addTag = (data) => request({ url: '/blogadmin/tag', method: 'post', data })
export const delTag = (ids) => request({ url: '/blogadmin/tag/' + ids, method: 'delete' })

export const listComment = (query) => request({ url: '/blogadmin/comment/list', method: 'get', params: query })
export const approveComment = (ids) => request({ url: '/blogadmin/comment/approve/' + ids, method: 'put' })
export const delComment = (ids) => request({ url: '/blogadmin/comment/' + ids, method: 'delete' })
