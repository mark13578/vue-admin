import { reactive } from 'vue'
import { listRole } from '@/api/system/role'
import { listPost } from '@/api/system/post'
import { listUser, getUser } from '@/api/system/user'
import { deptTreeSelect } from '@/api/system/user'

// 簽核人選擇器用的組織資料（角色、職務、部門樹各載一次；使用者名稱依需要查）
export const org = reactive({ loaded: false, roles: [], posts: [], depts: [], users: {} })
let loading = null

export function loadOrg() {
  if (org.loaded) return Promise.resolve()
  return loading ||= Promise.all([
    listRole({ pageNum: 1, pageSize: 200 }).then(r => { org.roles = r.rows || [] }),
    listPost({ pageNum: 1, pageSize: 200 }).then(r => { org.posts = r.rows || [] }),
    deptTreeSelect().then(r => { org.depts = r.data || [] })
  ]).then(() => { org.loaded = true }).finally(() => { loading = null })
}

export const roleName = id => org.roles.find(r => r.roleId === id)?.roleName
export const postName = id => org.posts.find(p => p.postId === id)?.postName
export const userName = id => org.users[id]

export function rememberUsers(rows) { for (const u of rows) org.users[u.userId] = u.nickName || u.userName }

export function searchUsers(keyword) {
  return listUser({ pageNum: 1, pageSize: 20, userName: keyword || undefined }).then(r => { rememberUsers(r.rows || []); return r.rows || [] })
}

export function ensureUser(id) {
  if (!id || org.users[id]) return Promise.resolve()
  return getUser(id).then(r => { if (r.data) org.users[id] = r.data.nickName || r.data.userName }).catch(() => {})
}
