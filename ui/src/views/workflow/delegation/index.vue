<template>
  <div class="app-container">
    <el-alert type="info" :closable="false" show-icon style="margin-bottom: 12px" title="出差、請假時指定代理人：期間內輪到你的新待辦會直接交給代理人處理，簽核紀錄會標示「代 你」。已經在你名下的待辦不受影響，可自行轉交。" />
    <el-button type="primary" plain icon="Plus" style="margin-bottom: 10px" @click="add">新增代理</el-button>
    <el-table :data="rows" v-loading="loading">
      <el-table-column label="代理人" prop="delegateName" min-width="120" />
      <el-table-column label="期間" min-width="300"><template #default="{ row }">{{ fmt(row.startTime) }} ～ {{ fmt(row.endTime) }}</template></el-table-column>
      <el-table-column label="範圍" min-width="140"><template #default="{ row }">{{ row.definitionCode || '全部流程' }}</template></el-table-column>
      <el-table-column label="狀態" width="100"><template #default="{ row }"><el-tag :type="state(row).type">{{ state(row).text }}</el-tag></template></el-table-column>
      <el-table-column label="備註" prop="remark" min-width="140" show-overflow-tooltip />
      <el-table-column label="操作" width="140"><template #default="{ row }"><el-button link type="primary" icon="Edit" @click="edit(row)">修改</el-button><el-button link type="danger" icon="Delete" @click="remove(row)">刪除</el-button></template></el-table-column>
    </el-table>

    <el-divider content-position="left">常用意見片語</el-divider>
    <div class="hint" style="margin-bottom: 8px">處理待辦時可一鍵帶入意見欄。最多 30 句，每句 200 字內。</div>
    <div style="margin-bottom: 8px"><el-tag v-for="(p, i) in phrases" :key="i" closable style="margin: 0 6px 6px 0" @close="phrases.splice(i, 1)">{{ p }}</el-tag></div>
    <el-input v-model="newPhrase" placeholder="輸入片語後按 Enter 或「加入」" style="width: 360px" maxlength="200" @keyup.enter="addPhrase" /><el-button style="margin-left: 8px" @click="addPhrase">加入</el-button>
    <el-button type="primary" plain @click="storePhrases">儲存片語</el-button>

    <el-divider content-position="left">簽名／電子章</el-divider>
    <div class="hint" style="margin-bottom: 8px">PNG 或 JPEG，200 KB 以內（建議透明背景）。只在列印簽核單時，顯示在你「同意」的那一列。</div>
    <img v-if="signature" :src="signature" style="max-height: 80px; border: 1px dashed #ccc; padding: 4px; display: block; margin-bottom: 8px" />
    <el-upload :show-file-list="false" accept="image/png,image/jpeg" :auto-upload="false" :on-change="pickSignature"><el-button icon="Upload">選擇圖片</el-button></el-upload>
    <el-button v-if="signature" type="danger" link style="margin-left: 8px" @click="clearSignature">清除</el-button>

    <el-dialog v-model="open" :title="form.delegationId ? '修改代理' : '新增代理'" width="480px" append-to-body>
      <el-form :model="form" label-width="90px">
        <el-form-item label="代理人"><el-select v-model="form.delegateId" filterable remote :remote-method="search" placeholder="輸入帳號搜尋" style="width: 100%"><el-option v-for="u in users" :key="u.userId" :label="`${u.nickName}（${u.userName}）`" :value="u.userId" /></el-select></el-form-item>
        <el-form-item label="期間"><el-date-picker v-model="range" type="datetimerange" start-placeholder="開始" end-placeholder="結束" style="width: 100%" /></el-form-item>
        <el-form-item label="流程"><el-select v-model="form.definitionCode" clearable placeholder="全部流程" style="width: 100%"><el-option v-for="w in flows" :key="w.code" :label="`${w.name}（${w.code}）`" :value="w.code" /></el-select></el-form-item>
        <el-form-item label="啟用"><el-switch v-model="form.enabled" /></el-form-item>
        <el-form-item label="備註"><el-input v-model="form.remark" /></el-form-item>
      </el-form>
      <template #footer><el-button @click="open = false">取消</el-button><el-button type="primary" @click="save">確定</el-button></template>
    </el-dialog>
  </div>
</template>

<script setup name="WfDelegation">
import { ref, reactive, getCurrentInstance } from 'vue'
import { myDelegations, saveDelegation, delDelegation, startable, myPhrases, savePhrases, mySignature, saveSignature } from '@/api/workflow'
import { searchUsers } from '../components/org'
import { fmt } from '../components/wfText'

const { proxy } = getCurrentInstance()
const rows = ref([]); const loading = ref(false); const open = ref(false); const users = ref([]); const flows = ref([]); const range = ref([])
const form = reactive({})

function state(r) { const n = Date.now(); if (!r.enabled) return { text: '停用', type: 'info' }; if (new Date(r.endTime + 'Z') < n) return { text: '已結束', type: 'info' }; if (new Date(r.startTime + 'Z') > n) return { text: '尚未開始', type: 'warning' }; return { text: '代理中', type: 'success' } }
function load() { loading.value = true; myDelegations().then(r => { rows.value = r.data }).finally(() => loading.value = false) }
function search(q) { searchUsers(q).then(r => { users.value = r }) }
async function prep() { flows.value = (await startable().catch(() => ({ data: [] }))).data; if (!users.value.length) search('') }
async function add() { await prep(); Object.keys(form).forEach(k => delete form[k]); Object.assign(form, { enabled: true }); range.value = []; open.value = true }
async function edit(r) {
  await prep(); Object.keys(form).forEach(k => delete form[k]); Object.assign(form, r)
  if (!users.value.some(u => u.userId === r.delegateId)) users.value.push({ userId: r.delegateId, nickName: r.delegateName, userName: '' })
  range.value = [new Date(r.startTime + 'Z'), new Date(r.endTime + 'Z')]; open.value = true
}
async function save() {
  if (!form.delegateId || range.value?.length !== 2) return proxy.$modal.msgWarning('請選擇代理人與期間')
  await saveDelegation({ ...form, startTime: range.value[0], endTime: range.value[1] })
  proxy.$modal.msgSuccess('已儲存'); open.value = false; load()
}
function remove(r) { proxy.$modal.confirm('確定刪除這筆代理設定？').then(() => delDelegation(r.delegationId)).then(() => { load(); proxy.$modal.msgSuccess('已刪除') }) }
load()

const phrases = ref([]); const newPhrase = ref(''); const signature = ref(null)
myPhrases().then(r => { phrases.value = r.data || [] }); mySignature().then(r => { signature.value = r.data })
function addPhrase() { const v = newPhrase.value.trim(); if (v && !phrases.value.includes(v)) phrases.value.push(v); newPhrase.value = '' }
async function storePhrases() { await savePhrases(phrases.value); proxy.$modal.msgSuccess('已儲存') }
function pickSignature(f) {
  if (f.raw.size > 200 * 1024) return proxy.$modal.msgWarning('圖片請小於 200 KB')
  const rd = new FileReader()
  rd.onload = async () => { await saveSignature(rd.result); signature.value = rd.result; proxy.$modal.msgSuccess('已儲存') }
  rd.readAsDataURL(f.raw)
}
async function clearSignature() { await saveSignature(null); signature.value = null }
</script>
