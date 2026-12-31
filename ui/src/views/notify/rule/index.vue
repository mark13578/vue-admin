<template>
  <div class="app-container">
    <el-alert type="info" :closable="false" show-icon class="mb8"
      title="規則決定「某件事發生時，誰、用哪個通道、收到哪個範本」。事件由系統與擴充模組（例如簽核）提供；沒有規則的事件不會發出任何通知。" />
    <el-form :model="queryParams" ref="queryRef" :inline="true">
      <el-form-item label="規則名稱" prop="ruleName"><el-input v-model="queryParams.ruleName" clearable style="width: 180px" @keyup.enter="handleQuery" /></el-form-item>
      <el-form-item label="事件" prop="eventCode">
        <el-select v-model="queryParams.eventCode" clearable placeholder="全部" style="width: 220px"><el-option v-for="e in events" :key="e.code" :label="e.name" :value="e.code" /></el-select>
      </el-form-item>
      <el-form-item><el-button type="primary" icon="Search" @click="handleQuery">搜尋</el-button><el-button icon="Refresh" @click="resetQuery">重置</el-button></el-form-item>
    </el-form>
    <el-row :gutter="10" class="mb8">
      <el-col :span="1.5"><el-button type="primary" plain icon="Plus" @click="handleAdd" v-hasPermi="['notify:rule:add']">新增</el-button></el-col>
      <el-col :span="1.5"><el-button type="success" plain icon="Edit" :disabled="single" @click="handleUpdate()" v-hasPermi="['notify:rule:edit']">修改</el-button></el-col>
      <el-col :span="1.5"><el-button type="danger" plain icon="Delete" :disabled="multiple" @click="handleDelete()" v-hasPermi="['notify:rule:remove']">刪除</el-button></el-col>
    </el-row>
    <el-table v-loading="loading" :data="list" @selection-change="handleSelectionChange">
      <el-table-column type="selection" width="55" align="center" />
      <el-table-column label="規則名稱" prop="ruleName" :show-overflow-tooltip="true" />
      <el-table-column label="事件" width="220"><template #default="s">{{ eventName(s.row.eventCode) }}</template></el-table-column>
      <el-table-column label="範本" prop="templateCode" width="160" />
      <el-table-column label="通道" width="220"><template #default="s"><el-tag v-for="c in s.row.channels.split(',')" :key="c" class="mr4" size="small">{{ channelNames[c] || c }}</el-tag></template></el-table-column>
      <el-table-column label="啟用" align="center" width="80"><template #default="s"><el-tag :type="s.row.enabled ? 'success' : 'info'">{{ s.row.enabled ? '是' : '否' }}</el-tag></template></el-table-column>
      <el-table-column label="操作" align="center" width="140">
        <template #default="s">
          <el-button link type="primary" icon="Edit" @click="handleUpdate(s.row)" v-hasPermi="['notify:rule:edit']">修改</el-button>
          <el-button link type="primary" icon="Delete" @click="handleDelete(s.row)" v-hasPermi="['notify:rule:remove']">刪除</el-button>
        </template>
      </el-table-column>
    </el-table>
    <pagination v-show="total > 0" :total="total" v-model:page="queryParams.pageNum" v-model:limit="queryParams.pageSize" @pagination="getList" />

    <el-dialog :title="title" v-model="open" width="680px" append-to-body>
      <el-form ref="formRef" :model="form" :rules="rules" label-width="110px">
        <el-form-item label="規則名稱" prop="ruleName"><el-input v-model="form.ruleName" /></el-form-item>
        <el-form-item label="事件" prop="eventCode">
          <el-select v-model="form.eventCode" filterable allow-create placeholder="選擇或輸入事件代碼" style="width: 100%">
            <el-option v-for="e in events" :key="e.code" :label="e.name + '（' + e.code + '）'" :value="e.code" />
          </el-select>
          <div class="hint" v-if="currentEvent && currentEvent.parameters.length">可用參數：{{ currentEvent.parameters.join('、') }}</div>
        </el-form-item>
        <el-form-item label="通知範本" prop="templateCode">
          <el-select v-model="form.templateCode" filterable placeholder="選擇範本" style="width: 100%"><el-option v-for="t in templates" :key="t.templateCode" :label="t.templateName + '（' + t.templateCode + '）'" :value="t.templateCode" /></el-select>
        </el-form-item>
        <el-form-item label="通道" prop="channelList">
          <el-checkbox-group v-model="form.channelList"><el-checkbox v-for="(n, k) in channelNames" :key="k" :value="k">{{ n }}</el-checkbox></el-checkbox-group>
          <div class="hint">還沒啟用的通道不會發送，會在「發送紀錄」顯示為略過。</div>
        </el-form-item>
        <el-form-item label="收件對象">
          <div style="width:100%">
            <div v-for="(r, i) in form.recipients" :key="i" style="display:flex;gap:8px;margin-bottom:6px">
              <el-select v-model="r.type" style="width: 160px" @change="r.value = ''">
                <el-option label="指定使用者" value="user" /><el-option label="指定角色" value="role" /><el-option label="由事件參數決定" value="param" /><el-option label="呼叫端指定" value="caller" />
              </el-select>
              <el-select v-if="r.type === 'user'" v-model="r.value" filterable placeholder="選擇使用者" style="flex:1"><el-option v-for="u in users" :key="u.userId" :label="u.nickName + '（' + u.userName + '）'" :value="String(u.userId)" /></el-select>
              <el-select v-else-if="r.type === 'role'" v-model="r.value" filterable placeholder="選擇角色" style="flex:1"><el-option v-for="x in roles" :key="x.roleId" :label="x.roleName" :value="String(x.roleId)" /></el-select>
              <el-input v-else-if="r.type === 'param'" v-model="r.value" placeholder="參數名稱，例如 approverId（值為使用者編號，多人用逗號）" style="flex:1" />
              <span v-else class="hint" style="flex:1;line-height:32px">由發出事件的程式決定（例如簽核時的「目前簽核者」）</span>
              <el-button icon="Delete" circle @click="form.recipients.splice(i, 1)" />
            </div>
            <el-button icon="Plus" @click="form.recipients.push({ type: 'user', value: '' })">加一個對象</el-button>
          </div>
        </el-form-item>
        <el-form-item label="啟用"><el-switch v-model="form.enabled" /></el-form-item>
        <el-form-item label="備註"><el-input v-model="form.remark" /></el-form-item>
      </el-form>
      <template #footer><el-button type="primary" @click="submitForm">確 定</el-button><el-button @click="open = false">取 消</el-button></template>
    </el-dialog>
  </div>
</template>

<script setup name="NotifyRule">
import { listRule, getRule, addRule, updateRule, delRule, listEvents, templateOptions } from "@/api/notify"
import { listUser } from "@/api/system/user"
import { listRole } from "@/api/system/role"
const { proxy } = getCurrentInstance()
const channelNames = { email: "Email", line: "LINE", wechat: "微信公眾號", inapp: "站內信" }
const list = ref([]); const open = ref(false); const loading = ref(true); const ids = ref([])
const single = ref(true); const multiple = ref(true); const total = ref(0); const title = ref("")
const events = ref([]); const templates = ref([]); const users = ref([]); const roles = ref([])
const data = reactive({
  form: {},
  queryParams: { pageNum: 1, pageSize: 10, ruleName: undefined, eventCode: undefined },
  rules: {
    ruleName: [{ required: true, message: "規則名稱不能為空", trigger: "blur" }],
    eventCode: [{ required: true, message: "請選擇事件", trigger: "change" }],
    templateCode: [{ required: true, message: "請選擇範本", trigger: "change" }],
    channelList: [{ type: "array", required: true, message: "請至少選一個通道", trigger: "change" }]
  }
})
const { queryParams, form, rules } = toRefs(data)
const currentEvent = computed(() => events.value.find(e => e.code === form.value.eventCode))
const eventName = (code) => events.value.find(e => e.code === code)?.name || code

function getList() { loading.value = true; listRule(queryParams.value).then(r => { list.value = r.rows; total.value = r.total }).finally(() => loading.value = false) }
function handleQuery() { queryParams.value.pageNum = 1; getList() }
function resetQuery() { proxy.resetForm("queryRef"); handleQuery() }
function handleSelectionChange(sel) { ids.value = sel.map(i => i.ruleId); single.value = sel.length != 1; multiple.value = !sel.length }
function reset() { form.value = { ruleId: undefined, ruleName: "", eventCode: "", templateCode: "", channelList: ["inapp"], recipients: [{ type: "user", value: "" }], enabled: true, remark: "" }; proxy.resetForm("formRef") }
function loadOptions() {
  templateOptions().then(r => templates.value = r.data)
  listUser({ pageNum: 1, pageSize: 200 }).then(r => users.value = r.rows)
  listRole({ pageNum: 1, pageSize: 200 }).then(r => roles.value = r.rows)
}
function handleAdd() { reset(); loadOptions(); open.value = true; title.value = "新增通知規則" }
function handleUpdate(row) {
  reset(); loadOptions()
  getRule(row?.ruleId || ids.value[0]).then(r => {
    const x = r.data
    form.value = { ...x, channelList: x.channels.split(",").filter(Boolean), recipients: JSON.parse(x.recipientsJson || "[]") }
    open.value = true; title.value = "修改通知規則"
  })
}
function submitForm() {
  proxy.$refs["formRef"].validate(valid => {
    if (!valid) return
    const body = { ...form.value, channels: form.value.channelList.join(","), recipientsJson: JSON.stringify(form.value.recipients) }
    delete body.channelList; delete body.recipients
    const req = body.ruleId != undefined ? updateRule : addRule
    req(body).then(() => { proxy.$modal.msgSuccess("儲存成功"); open.value = false; getList() })
  })
}
function handleDelete(row) {
  const target = row?.ruleId || ids.value
  proxy.$modal.confirm("是否確認刪除選取的通知規則？").then(() => delRule(target)).then(() => { getList(); proxy.$modal.msgSuccess("刪除成功") }).catch(() => {})
}
listEvents().then(r => events.value = r.data)
getList()
</script>

<style scoped>
.hint { color: #909399; font-size: 12px; }
.mr4 { margin-right: 4px; }
</style>
