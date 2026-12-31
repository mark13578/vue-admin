// 流程圖資料（與後端 WfGraph 的 JSON 相同）與 bpmn.js 之間的轉換與預設值

export const NODE_TYPES = { start: 'start', end: 'end', approval: 'approval', exclusive: 'exclusive', split: 'parallelSplit', join: 'parallelJoin', sub: 'subprocess' }

export const MODE_OPTIONS = [
  { value: 'all', label: '會簽（全部同意）' },
  { value: 'any', label: '或簽（任一人同意）' },
  { value: 'ratio', label: '比例（同意人數達比例）' }
]
export const SELF_OPTIONS = [
  { value: 'skip', label: '自動略過這一關' },
  { value: 'up', label: '改找上一級主管' },
  { value: 'allow', label: '照常自己簽' }
]
export const APPROVER_TYPES = [
  { value: 'deptLeader', label: '部門主管' },
  { value: 'user', label: '指定人員' },
  { value: 'role', label: '角色' },
  { value: 'post', label: '職務' },
  { value: 'deptPost', label: '指定部門的職務' },
  { value: 'field', label: '表單欄位指定' },
  { value: 'initiator', label: '起單人自己' }
]
export const OPS = [
  { value: 'eq', label: '等於' }, { value: 'ne', label: '不等於' },
  { value: 'gt', label: '大於' }, { value: 'ge', label: '大於等於' },
  { value: 'lt', label: '小於' }, { value: 'le', label: '小於等於' },
  { value: 'in', label: '屬於（逗號分隔）' }, { value: 'contains', label: '包含' }
]

export function approverText(a, ctx = {}) {
  switch (a.type) {
    case 'deptLeader': return a.level <= 1 ? '申請人部門主管' : `申請人往上第 ${a.level} 級主管`
    case 'user': return ctx.userName?.(a.userId) || `人員 #${a.userId}`
    case 'role': return '角色：' + (ctx.roleName?.(a.roleId) || a.roleId)
    case 'post': return '職務：' + (ctx.postName?.(a.postId) || a.postId)
    case 'deptPost': return `部門 #${a.deptId} 的 ${ctx.postName?.(a.postId) || a.postId}`
    case 'field': return `表單欄位「${a.field}」`
    case 'initiator': return '起單人自己'
  }
  return a.type
}

export function newApprover(type = 'deptLeader') {
  return { type, level: 1 }
}

export function newApproval(id, name = '簽核') {
  return { id, type: 'approval', name, mode: 'all', ratio: 50, selfRule: 'skip', timeoutHours: 0, approvers: [newApprover()], conditions: undefined }
}

export function emptyGraph() {
  return {
    nodes: [{ id: 'start', type: 'start', name: '開始' }, newApproval('step1', '主管簽核'), { id: 'end', type: 'end', name: '結束' }],
    edges: [{ from: 'start', to: 'step1' }, { from: 'step1', to: 'end' }]
  }
}

export function normalizeGraph(g) {
  const graph = { nodes: [], edges: [] }
  for (const n of g?.nodes || []) {
    const node = { ...n }
    if (node.type === 'approval') {
      node.approvers = (node.approvers || []).map(a => ({ level: 1, ...a }))
      node.mode ||= 'all'; node.ratio ||= 50; node.selfRule ||= 'skip'; node.timeoutHours ||= 0
    }
    if (node.type === 'subprocess') { node.subOnReject ||= 'reject'; node.subCopyBack = !!node.subCopyBack; node.subDefinitionCode ||= '' }
    graph.nodes.push(node)
  }
  for (const e of g?.edges || []) graph.edges.push({ from: e.from, to: e.to, isDefault: !!e.isDefault, conditions: (e.conditions || []).map(c => ({ ...c })) })
  return graph
}

// ---------------- 簽核線（單線流程）----------------

/** 流程是不是「開始 → 簽核 → 簽核 … → 結束」的單線？是的話回傳簽核節點順序，否則回傳 null。 */
export function linearSteps(g) {
  const start = g.nodes.find(n => n.type === 'start')
  if (!start) return null
  const steps = []
  let cur = start; const seen = new Set()
  for (;;) {
    if (seen.has(cur.id)) return null
    seen.add(cur.id)
    const out = g.edges.filter(e => e.from === cur.id)
    if (out.length !== 1) return cur.type === 'end' && seen.size === g.nodes.length ? steps : null
    if (g.edges.filter(e => e.to === out[0].to).length !== 1) return null
    cur = g.nodes.find(n => n.id === out[0].to)
    if (!cur) return null
    if (cur.type === 'approval') steps.push(cur)
    else if (cur.type !== 'end') return null
  }
}

export function setLinear(g, steps) {
  const start = g.nodes.find(n => n.type === 'start') || { id: 'start', type: 'start', name: '開始' }
  const end = g.nodes.find(n => n.type === 'end') || { id: 'end', type: 'end', name: '結束' }
  g.nodes = [start, ...steps, end]
  const ids = g.nodes.map(n => n.id)
  g.edges = ids.slice(0, -1).map((id, i) => ({ from: id, to: ids[i + 1], isDefault: false, conditions: [] }))
}

// ---------------- 轉成 BPMN XML（只含結構與位置）----------------

const SIZE = { start: [36, 36], end: [36, 36], approval: [110, 70], subprocess: [110, 70], exclusive: [50, 50], parallelSplit: [50, 50], parallelJoin: [50, 50] }
const TAG = { start: 'startEvent', end: 'endEvent', approval: 'userTask', subprocess: 'callActivity', exclusive: 'exclusiveGateway', parallelSplit: 'parallelGateway', parallelJoin: 'parallelGateway' }
const esc = s => String(s ?? '').replace(/[<>&"']/g, c => ({ '<': '&lt;', '>': '&gt;', '&': '&amp;', '"': '&quot;', "'": '&apos;' }[c]))

function autoLayout(g) {
  // 依距離開始節點的最長路徑分欄，同欄由上而下排
  const depth = {}
  const visit = (id, d) => { if ((depth[id] ?? -1) >= d) return; depth[id] = d; g.edges.filter(e => e.from === id).forEach(e => visit(e.to, d + 1)) }
  g.nodes.filter(n => n.type === 'start').forEach(n => visit(n.id, 0))
  const rows = {}
  for (const n of g.nodes) {
    if (n.x != null && n.y != null) continue
    const d = depth[n.id] ?? 0
    const r = rows[d] = (rows[d] ?? -1) + 1
    const [w, h] = SIZE[n.type] || [100, 80]
    n._x = 80 + d * 170 + (110 - w) / 2
    n._y = 80 + r * 120 + (70 - h) / 2
  }
}

export function toBpmnXml(g) {
  autoLayout(g)
  const pos = n => [n.x ?? n._x, n.y ?? n._y]
  const byId = Object.fromEntries(g.nodes.map(n => [n.id, n]))
  const nodes = g.nodes.map(n => `<bpmn:${TAG[n.type]} id="${esc(n.id)}" name="${esc(n.name)}" />`).join('')
  const flows = g.edges.map((e, i) => `<bpmn:sequenceFlow id="Flow_${i}" sourceRef="${esc(e.from)}" targetRef="${esc(e.to)}" />`).join('')
  const shapes = g.nodes.map(n => { const [x, y] = pos(n); const [w, h] = SIZE[n.type] || [100, 80]
    return `<bpmndi:BPMNShape id="${esc(n.id)}_di" bpmnElement="${esc(n.id)}"><dc:Bounds x="${x}" y="${y}" width="${w}" height="${h}" /></bpmndi:BPMNShape>` }).join('')
  const edges = g.edges.map((e, i) => {
    const a = byId[e.from], b = byId[e.to]; if (!a || !b) return ''
    const [ax, ay] = pos(a), [bx, by] = pos(b), [aw, ah] = SIZE[a.type], [bw, bh] = SIZE[b.type]
    return `<bpmndi:BPMNEdge id="Flow_${i}_di" bpmnElement="Flow_${i}"><di:waypoint x="${ax + aw}" y="${ay + ah / 2}" /><di:waypoint x="${bx}" y="${by + bh / 2}" /></bpmndi:BPMNEdge>`
  }).join('')
  return `<?xml version="1.0" encoding="UTF-8"?><bpmn:definitions xmlns:bpmn="http://www.omg.org/spec/BPMN/20100524/MODEL" xmlns:bpmndi="http://www.omg.org/spec/BPMN/20100524/DI" xmlns:dc="http://www.omg.org/spec/DD/20100524/DC" xmlns:di="http://www.omg.org/spec/DD/20100524/DI" id="Defs" targetNamespace="http://markke/wf"><bpmn:process id="Process_1" isExecutable="false">${nodes}${flows}</bpmn:process><bpmndi:BPMNDiagram id="D1"><bpmndi:BPMNPlane id="P1" bpmnElement="Process_1">${shapes}${edges}</bpmndi:BPMNPlane></bpmndi:BPMNDiagram></bpmn:definitions>`
}

const TYPE_OF = { 'bpmn:StartEvent': 'start', 'bpmn:EndEvent': 'end', 'bpmn:UserTask': 'approval', 'bpmn:CallActivity': 'subprocess', 'bpmn:ExclusiveGateway': 'exclusive' }

/** 從畫布讀回流程圖，保留 model 裡既有的簽核設定（用節點編號與連線兩端對應）。 */
export function readCanvas(modeler, model) {
  const all = modeler.get('elementRegistry').getAll().filter(e => e.businessObject && !e.labelTarget && e.type !== 'label')
  const shapes = all.filter(e => TYPE_OF[e.type] || e.type === 'bpmn:ParallelGateway')
  const flows = all.filter(e => e.type === 'bpmn:SequenceFlow')
  const old = Object.fromEntries(model.nodes.map(n => [n.id, n]))
  const nodes = shapes.map(el => {
    let type = TYPE_OF[el.type]
    if (!type) type = (el.incoming || []).filter(c => c.type === 'bpmn:SequenceFlow').length > 1 ? 'parallelJoin' : 'parallelSplit'
    const prev = old[el.id]
    const plain = t => t !== 'approval' && t !== 'subprocess'
    const n = prev && (prev.type === type || (plain(prev.type) && plain(type))) ? prev : { id: el.id }
    n.id = el.id; n.type = type
    n.name = el.businessObject.name || n.name || defaultName(type)
    n.x = Math.round(el.x); n.y = Math.round(el.y)
    if (type === 'approval' && !n.approvers) Object.assign(n, newApproval(el.id, n.name), { name: n.name })
    if (type === 'subprocess' && n.subOnReject == null) Object.assign(n, { subDefinitionCode: '', subOnReject: 'reject', subCopyBack: false })
    return n
  })
  const oldEdge = Object.fromEntries(model.edges.map(e => [e.from + '→' + e.to, e]))
  const edges = flows.map(f => oldEdge[f.source.id + '→' + f.target.id] || { from: f.source.id, to: f.target.id, isDefault: false, conditions: [] })
  model.nodes = nodes; model.edges = edges
}

export function defaultName(type) {
  return { start: '開始', end: '結束', approval: '簽核', subprocess: '子流程', exclusive: '條件分支', parallelSplit: '並簽分流', parallelJoin: '並簽匯合' }[type] || type
}

/** 送給後端前去掉只給畫面用的欄位。 */
export function cleanGraph(model) {
  return {
    nodes: model.nodes.map(({ _x, _y, ...n }) => n),
    edges: model.edges.map(e => ({ from: e.from, to: e.to, isDefault: !!e.isDefault, conditions: (e.conditions || []).filter(c => c.field) }))
  }
}
