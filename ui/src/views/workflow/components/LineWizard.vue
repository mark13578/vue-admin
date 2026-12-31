<template>
  <div class="wizard">
    <el-alert v-if="!steps" type="warning" show-icon :closable="false" title="這個流程含有分支或並簽，不是單一簽核線" description="請切到「進階（流程圖）」編輯。如果要改回簽核線，需要先把流程整理成單線。" />
    <template v-else>
      <div class="intro">依序由上到下簽核。需要條件分支或並簽時，用「進階（流程圖）」。</div>
      <div class="line">
        <div class="cap start">起單人送出</div>
        <template v-for="(s, i) in steps" :key="s.id">
          <div class="arrow">↓</div>
          <el-card shadow="never" class="step">
            <template #header>
              <div class="head">
                <b>第 {{ i + 1 }} 關</b>
                <span class="sum">{{ summary(s) }}</span>
                <span class="ops">
                  <el-button link icon="ArrowUp" :disabled="i === 0" @click="move(i, -1)" />
                  <el-button link icon="ArrowDown" :disabled="i === steps.length - 1" @click="move(i, 1)" />
                  <el-button link :icon="open === s.id ? 'ArrowUp' : 'Edit'" type="primary" @click="open = open === s.id ? '' : s.id">{{ open === s.id ? '收合' : '設定' }}</el-button>
                  <el-button link type="danger" icon="Delete" :disabled="steps.length <= 1" @click="remove(i)" />
                </span>
              </div>
            </template>
            <NodeForm v-if="open === s.id" :node="s" />
          </el-card>
        </template>
        <div class="arrow">↓</div>
        <div class="cap end">核准結案</div>
      </div>
      <el-button type="primary" plain icon="Plus" style="margin-top: 12px" @click="add">新增一關</el-button>
    </template>
  </div>
</template>

<script setup>
import { computed, ref } from 'vue'
import NodeForm from './NodeForm.vue'
import { linearSteps, setLinear, newApproval, approverText, MODE_OPTIONS } from './graphModel'
import { roleName, postName, userName } from './org'

const model = defineModel({ type: Object, required: true })
const open = ref('')
const steps = computed(() => linearSteps(model.value))
const ctx = { roleName, postName, userName }

function summary(s) {
  const who = (s.approvers || []).map(a => approverText(a, ctx)).join('、') || '（尚未設定簽核人）'
  const m = (s.approvers || []).length > 1 ? '｜' + (MODE_OPTIONS.find(x => x.value === s.mode)?.label.split('（')[0] || '') : ''
  return `${s.name}：${who}${m}`
}
function nextId() { let n = 1; const ids = new Set(model.value.nodes.map(x => x.id)); while (ids.has('step' + n)) n++; return 'step' + n }
function add() { const s = newApproval(nextId(), '簽核'); setLinear(model.value, [...steps.value, s]); open.value = s.id }
function remove(i) { const a = [...steps.value]; a.splice(i, 1); setLinear(model.value, a) }
function move(i, d) { const a = [...steps.value]; [a[i], a[i + d]] = [a[i + d], a[i]]; setLinear(model.value, a) }
</script>

<style scoped>
.intro { color: #909399; margin-bottom: 12px; font-size: 13px }
.line { max-width: 760px }
.cap { padding: 8px 14px; border-radius: 16px; display: inline-block; font-size: 13px }
.start { background: #e1f3d8; color: #529b2e } .end { background: #fde2e2; color: #c45656 }
.arrow { padding: 4px 0 4px 24px; color: #909399 }
.head { display: flex; align-items: center; gap: 12px }
.sum { flex: 1; color: #606266; overflow: hidden; text-overflow: ellipsis; white-space: nowrap }
.ops { white-space: nowrap }
</style>
