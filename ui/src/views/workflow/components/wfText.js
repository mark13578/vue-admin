export const INSTANCE_STATUS = {
  running: { text: '進行中', type: 'primary' }, paused: { text: '暫停（找不到簽核人）', type: 'danger' }, returned: { text: '被退回', type: 'warning' },
  approved: { text: '已核准', type: 'success' }, rejected: { text: '已否決', type: 'danger' }, withdrawn: { text: '已撤回', type: 'info' }
}
export const TASK_STATUS = {
  pending: '待處理', waiting: '等待加簽', approved: '已同意', returned: '已退回', rejected: '已否決', transferred: '已轉交', cancelled: '已取消', done: '已完成'
}
export const ACTION_TEXT = {
  start: '起單', approve: '同意', returnPrevious: '退回上一關', returnInitiator: '退回起單人', reject: '否決', transfer: '轉交', addSign: '加簽',
  resubmit: '重新送出', skip: '自動略過', subStart: '起子單', subApproved: '子單核准', subRejected: '子單未通過', autoSkip: '逾時略過', approved: '核准結案', rejected: '否決結案', withdrawn: '撤回', pause: '暫停', resume: '恢復', returned: '退回'
}
export const KIND_TEXT = { normal: '', addsign: '（加簽）', resubmit: '（重新送出）' }
export const statusTag = s => INSTANCE_STATUS[s] || { text: s, type: 'info' }

export function toRows(obj) {
  return Object.entries(obj || {}).filter(([, v]) => v === null || ['string', 'number', 'boolean'].includes(typeof v)).map(([key, v]) => ({ key, value: String(v ?? '') }))
}
export function fromRows(rows) {
  const o = {}
  for (const r of rows) { const k = r.key.trim(); if (!k) continue; o[k] = r.value.trim() !== '' && !isNaN(Number(r.value)) ? Number(r.value) : r.value }
  return o
}

/** 伺服器時間是 UTC（沒有時區標記），轉成使用者本機時間顯示。 */
export function fmt(v) {
  if (!v) return ''
  const d = new Date(/[zZ]|[+-]\d\d:?\d\d$/.test(v) ? v : v + 'Z')
  if (isNaN(d)) return v
  const p = n => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}`
}
