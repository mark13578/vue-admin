<template>
  <div class="designer">
    <div ref="host" class="canvas"></div>
    <div class="panel">
      <div class="toolbar">
        <el-button size="small" icon="FullScreen" @click="fit">適合畫面</el-button>
        <el-button size="small" icon="ZoomIn" @click="zoom(0.2)" />
        <el-button size="small" icon="ZoomOut" @click="zoom(-0.2)" />
        <el-button size="small" icon="RefreshLeft" @click="modeler?.get('commandStack').undo()" />
        <el-button size="small" icon="RefreshRight" @click="modeler?.get('commandStack').redo()" />
      </div>
      <template v-if="sel.node">
        <div class="title">{{ typeText(sel.node.type) }}<el-button link type="danger" icon="Delete" @click="removeSel">刪除</el-button></div>
        <NodeForm :node="sel.node" @rename="rename" />
      </template>
      <template v-else-if="sel.edge">
        <div class="title">連線：{{ nameOf(sel.edge.from) }} → {{ nameOf(sel.edge.to) }}<el-button link type="danger" icon="Delete" @click="removeSel">刪除</el-button></div>
        <template v-if="fromExclusive">
          <el-checkbox v-model="sel.edge.isDefault" @change="onDefault">其他情況（沒有任何條件符合時走這條）</el-checkbox>
          <div v-if="!sel.edge.isDefault" style="margin-top: 10px">
            <div class="hint">全部條件都成立才走這條。</div>
            <div v-for="(c, i) in sel.edge.conditions" :key="i" class="cond">
              <el-input v-model="c.field" placeholder="表單欄位，例如 amount" style="width: 140px" />
              <el-select v-model="c.op" style="width: 130px"><el-option v-for="o in OPS" :key="o.value" :label="o.label" :value="o.value" /></el-select>
              <el-input v-model="c.value" placeholder="值" style="width: 100px" />
              <el-button link type="danger" icon="Delete" @click="sel.edge.conditions.splice(i, 1)" />
            </div>
            <el-button link type="primary" icon="Plus" @click="sel.edge.conditions.push({ field: '', op: 'eq', value: '' })">新增條件</el-button>
          </div>
        </template>
        <div v-else class="hint">只有從「條件分支」出來的連線需要設定條件。</div>
      </template>
      <div v-else class="empty">
        <p>左側工具列拖曳節點到畫布；點節點出現的「連線」圖示，拖到下一個節點。</p>
        <p>點選節點或連線，在這裡設定簽核人、簽核方式與條件。雙擊節點可以改名。</p>
      </div>
    </div>
  </div>
</template>

<script setup>
import { onMounted, onBeforeUnmount, reactive, ref, computed } from 'vue'
import BpmnModeler from 'bpmn-js/lib/Modeler'
import 'bpmn-js/dist/assets/diagram-js.css'
import 'bpmn-js/dist/assets/bpmn-js.css'
import 'bpmn-js/dist/assets/bpmn-font/css/bpmn.css'
import NodeForm from './NodeForm.vue'
import { OPS, toBpmnXml, readCanvas, defaultName } from './graphModel'

const model = defineModel({ type: Object, required: true })
const host = ref(null)
const modeler = ref(null)
const sel = reactive({ node: null, edge: null })

// ---- 自訂工具列與節點旁的快捷圖示：只留簽核會用到的 ----
class WfPalette {
  constructor(palette, create, elementFactory) { this._c = create; this._f = elementFactory; palette.registerProvider(this) }
  getPaletteEntries() {
    const mk = (type, className, title) => { const go = e => this._c.start(e, this._f.createShape({ type })); return { group: 'wf', className, title, action: { dragstart: go, click: go } } }
    return {
      'wf-approval': mk('bpmn:UserTask', 'bpmn-icon-user-task', '簽核節點'),
      'wf-sub': mk('bpmn:CallActivity', 'bpmn-icon-call-activity', '子流程（呼叫另一個流程）'),
      'wf-xor': mk('bpmn:ExclusiveGateway', 'bpmn-icon-gateway-xor', '條件分支'),
      'wf-par': mk('bpmn:ParallelGateway', 'bpmn-icon-gateway-parallel', '並簽（分流／匯合）'),
      'wf-start': mk('bpmn:StartEvent', 'bpmn-icon-start-event-none', '開始'),
      'wf-end': mk('bpmn:EndEvent', 'bpmn-icon-end-event-none', '結束')
    }
  }
}
WfPalette.$inject = ['palette', 'create', 'elementFactory']

class WfContextPad {
  constructor(contextPad, modeling, connect) { this._m = modeling; this._c = connect; contextPad.registerProvider(this) }
  getContextPadEntries(el) {
    const entries = {}
    if (el.type !== 'bpmn:SequenceFlow' && el.type !== 'bpmn:EndEvent') {
      const go = (e, element) => this._c.start(e, element)
      entries.connect = { group: 'edit', className: 'bpmn-icon-connection-multi', title: '連到下一個節點', action: { click: go, dragstart: go } }
    }
    entries.delete = { group: 'edit', className: 'bpmn-icon-trash', title: '刪除', action: { click: () => this._m.removeElements([el]) } }
    return entries
  }
}
WfContextPad.$inject = ['contextPad', 'modeling', 'connect']

const WfModule = {
  __init__: ['paletteProvider', 'contextPadProvider'],
  paletteProvider: ['type', WfPalette],
  contextPadProvider: ['type', WfContextPad]
}

const typeText = t => ({ start: '開始節點', end: '結束節點', approval: '簽核節點', subprocess: '子流程', exclusive: '條件分支', parallelSplit: '並簽分流', parallelJoin: '並簽匯合' }[t] || t)
const nameOf = id => model.value.nodes.find(n => n.id === id)?.name || id
const fromExclusive = computed(() => model.value.nodes.find(n => n.id === sel.edge?.from)?.type === 'exclusive')

function read() { if (modeler.value) readCanvas(modeler.value, model.value) }

async function load() {
  sel.node = sel.edge = null
  await modeler.value.importXML(toBpmnXml(model.value))
  fit()
}

function fit() { modeler.value?.get('canvas').zoom('fit-viewport', 'auto') }
function zoom(d) { const c = modeler.value.get('canvas'); c.zoom(c.zoom() + d) }

function select(e) {
  read()
  sel.node = sel.edge = null
  const el = e.newSelection?.[0]
  if (!el) return
  if (el.type === 'bpmn:SequenceFlow') sel.edge = model.value.edges.find(x => x.from === el.source.id && x.to === el.target.id) || null
  else sel.node = model.value.nodes.find(n => n.id === el.id) || null
}

function rename(node) {
  const el = modeler.value.get('elementRegistry').get(node.id)
  if (el) modeler.value.get('modeling').updateProperties(el, { name: node.name })
}

function removeSel() {
  const reg = modeler.value.get('elementRegistry')
  const el = sel.node ? reg.get(sel.node.id) : reg.getAll().find(x => x.type === 'bpmn:SequenceFlow' && x.source.id === sel.edge.from && x.target.id === sel.edge.to)
  if (el) modeler.value.get('modeling').removeElements([el])
  sel.node = sel.edge = null
}

// 同一個分支節點只能有一條「其他情況」
function onDefault(on) {
  if (on) for (const e of model.value.edges) if (e !== sel.edge && e.from === sel.edge.from) e.isDefault = false
}

let timer = 0
onMounted(async () => {
  modeler.value = new BpmnModeler({ container: host.value, additionalModules: [WfModule] })
  const bus = modeler.value.get('eventBus')
  bus.on('selection.changed', select)
  bus.on('commandStack.changed', () => { cancelAnimationFrame(timer); timer = requestAnimationFrame(read) })
  await load()
})
onBeforeUnmount(() => { cancelAnimationFrame(timer); modeler.value?.destroy() })

defineExpose({ read, load, fit, defaultName })
</script>

<style scoped>
.designer { display: flex; height: 100%; min-height: 480px; border: 1px solid #dcdfe6 }
.canvas { flex: 1; background: #fafafa; min-width: 0 }
.panel { width: 420px; border-left: 1px solid #dcdfe6; padding: 12px; overflow: auto }
.toolbar { margin-bottom: 12px }
.title { font-weight: bold; margin-bottom: 12px; display: flex; justify-content: space-between; align-items: center }
.hint { color: #909399; font-size: 12px; margin-bottom: 8px }
.empty { color: #909399; font-size: 13px; line-height: 1.7 }
.cond { display: flex; gap: 6px; align-items: center; margin-bottom: 8px }
</style>
