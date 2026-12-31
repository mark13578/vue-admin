import request from '@/utils/request'

// 部落格（擴充模組 MarkKe.Blog 提供的 API）
export const blogInfo = () => request({ url: '/blogadmin/article/info', method: 'get' })
export const listArticle = (query) => request({ url: '/blogadmin/article/list', method: 'get', params: query })
export const getArticle = (id) => request({ url: '/blogadmin/article/' + id, method: 'get' })
export const addArticle = (data) => request({ url: '/blogadmin/article', method: 'post', data })
export const updateArticle = (data) => request({ url: '/blogadmin/article', method: 'put', data })
export const delArticle = (ids) => request({ url: '/blogadmin/article/' + ids, method: 'delete' })
export const previewArticle = (content, contentType = 'md') => request({ url: '/blogadmin/article/preview', method: 'post', data: { content, contentType } })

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
export const replyComment = (data) => request({ url: '/blogadmin/comment/reply', method: 'post', data })

export const listEssay = (query) => request({ url: '/blogadmin/essay/list', method: 'get', params: query })
export const getEssay = (id) => request({ url: '/blogadmin/essay/' + id, method: 'get' })
export const addEssay = (data) => request({ url: '/blogadmin/essay', method: 'post', data })
export const updateEssay = (data) => request({ url: '/blogadmin/essay', method: 'put', data })
export const delEssay = (ids) => request({ url: '/blogadmin/essay/' + ids, method: 'delete' })

export const listLink = (query) => request({ url: '/blogadmin/link/list', method: 'get', params: query })
export const getLink = (id) => request({ url: '/blogadmin/link/' + id, method: 'get' })
export const addLink = (data) => request({ url: '/blogadmin/link', method: 'post', data })
export const updateLink = (data) => request({ url: '/blogadmin/link', method: 'put', data })
export const delLink = (ids) => request({ url: '/blogadmin/link/' + ids, method: 'delete' })

export const listFile = (query) => request({ url: '/blogadmin/file/list', method: 'get', params: query })
export const delFile = (ids) => request({ url: '/blogadmin/file/' + ids, method: 'delete' })
/** 上傳網址與表頭，給 el-upload 與富文本編輯器共用 */
export const blogUploadPath = '/blogadmin/file/upload'

export const listBlock = (query) => request({ url: '/blogadmin/block/list', method: 'get', params: query })
export const addBlock = (data) => request({ url: '/blogadmin/block', method: 'post', data })
export const delBlock = (ids) => request({ url: '/blogadmin/block/' + ids, method: 'delete' })

export const getStorage = () => request({ url: '/blogadmin/storage', method: 'get' })
export const saveStorage = (data) => request({ url: '/blogadmin/storage', method: 'put', data })
export const testStorage = (data) => request({ url: '/blogadmin/storage/test', method: 'post', data })
