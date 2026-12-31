<template>
  <div class="app-container">
    <el-form :model="queryParams" ref="queryRef" :inline="true">
      <el-form-item label="範本代碼" prop="templateCode"><el-input v-model="queryParams.templateCode" clearable style="width: 180px" @keyup.enter="handleQuery" /></el-form-item>
      <el-form-item label="範本名稱" prop="templateName"><el-input v-model="queryParams.templateName" clearable style="width: 180px" @keyup.enter="handleQuery" /></el-form-item>
      <el-form-item label="狀態" prop="status">
        <el-select v-model="queryParams.status" clearable placeholder="全部" style="width: 120px"><el-option label="正常" value="0" /><el-option label="停用" value="1" /></el-select>
      </el-form-item>
      <el-form-item><el-button type="primary" icon="Search" @click="handleQuery">搜尋</el-button><el-button icon="Refresh" @click="resetQuery">重置</el-button></el-form-item>
    </el-form>
    <el-row :gutter="10" class="mb8">
      <el-col :span="1.5"><el-button type="primary" plain icon="Plus" @click="handleAdd" v-hasPermi="['notify:template:add']">新增</el-button></el-col>
      <el-col :span="1.5"><el-button type="success" plain icon="Edit" :disabled="single" @click="handleUpdate()" v-hasPermi="['notify:template:edit']">修改</el-button></el-col>
      <el-col :span="1.5"><el-button type="danger" plain icon="Delete" :disabled="multiple" @click="handleDelete()" v-hasPermi="['notify:template:remove']">刪除</el-button></el-col>
    </el-row>
    <el-table v-loading="loading" :data="list" @selection-change="handleSelectionChange">
      <el-table-column type="selection" width="55" align="center" />
      <el-table-column label="範本代碼" prop="templateCode" width="200" />
      <el-table-column label="範本名稱" prop="templateName" :show-overflow-tooltip="true" />
      <el-table-column label="標題" prop="titleTpl" :show-overflow-tooltip="true" />
      <el-table-column label="內容" prop="contentTpl" :show-overflow-tooltip="true" />
      <el-table-column label="狀態" align="center" width="80"><template #default="s"><el-tag :type="s.row.status === '0' ? 'success' : 'danger'">{{ s.row.status === '0' ? '正常' : '停用' }}</el-tag></template></el-table-column>
      <el-table-column label="操作" align="center" width="140">
        <template #default="s">
          <el-button link type="primary" icon="Edit" @click="handleUpdate(s.row)" v-hasPermi="['notify:template:edit']">修改</el-button>
          <el-button link type="primary" icon="Delete" @click="handleDelete(s.row)" v-hasPermi="['notify:template:remove']">刪除</el-button>
        </template>
      </el-table-column>
    </el-table>
    <pagination v-show="total > 0" :total="total" v-model:page="queryParams.pageNum" v-model:limit="queryParams.pageSize" @pagination="getList" />

    <el-dialog :title="title" v-model="open" width="640px" append-to-body>
      <el-form ref="formRef" :model="form" :rules="rules" label-width="120px">
        <el-form-item label="範本代碼" prop="templateCode"><el-input v-model="form.templateCode" placeholder="英數字、底線、點，例如 leave.todo" /></el-form-item>
        <el-form-item label="範本名稱" prop="templateName"><el-input v-model="form.templateName" /></el-form-item>
        <el-form-item label="標題" prop="titleTpl"><el-input v-model="form.titleTpl" placeholder="例如：待辦：{{subject}}（Email 主旨、LINE 第一行）" /></el-form-item>
        <el-form-item label="內容" prop="contentTpl"><el-input v-model="form.contentTpl" type="textarea" :rows="4" placeholder="例如：{{applicant}} 的 {{subject}} 需要你處理" /></el-form-item>
        <el-form-item label="連結"><el-input v-model="form.linkTpl" placeholder="例如：/todo/{{id}}（選填）" /></el-form-item>
        <el-form-item label="微信模板編號"><el-input v-model="form.weChatTemplateId" placeholder="選填；留空則用客服訊息（使用者 48 小時內互動過才收得到）" /></el-form-item>
        <el-form-item label="微信欄位對應"><el-input v-model="form.weChatFieldsJson" type="textarea" :rows="2" placeholder='選填，例如 {"first":"{{title}}","keyword1":"{{applicant}}"}' /></el-form-item>
        <el-form-item label="狀態"><el-radio-group v-model="form.status"><el-radio value="0">正常</el-radio><el-radio value="1">停用</el-radio></el-radio-group></el-form-item>
        <el-form-item label="備註"><el-input v-model="form.remark" /></el-form-item>
        <div class="hint">用 <code>&#123;&#123;參數名&#125;&#125;</code> 插入參數，參數由程式碼或簽核流程在發送時帶入；沒帶到的參數會變成空白。</div>
      </el-form>
      <template #footer><el-button type="primary" @click="submitForm">確 定</el-button><el-button @click="open = false">取 消</el-button></template>
    </el-dialog>
  </div>
</template>

<script setup name="NotifyTemplate">
import { listTemplate, getTemplate, addTemplate, updateTemplate, delTemplate } from "@/api/notify"
const { proxy } = getCurrentInstance()
const list = ref([]); const open = ref(false); const loading = ref(true); const ids = ref([])
const single = ref(true); const multiple = ref(true); const total = ref(0); const title = ref("")
const data = reactive({
  form: {},
  queryParams: { pageNum: 1, pageSize: 10, templateCode: undefined, templateName: undefined, status: undefined },
  rules: {
    templateCode: [{ required: true, message: "範本代碼不能為空", trigger: "blur" }],
    templateName: [{ required: true, message: "範本名稱不能為空", trigger: "blur" }],
    contentTpl: [{ required: true, message: "內容不能為空", trigger: "blur" }]
  }
})
const { queryParams, form, rules } = toRefs(data)
function getList() { loading.value = true; listTemplate(queryParams.value).then(r => { list.value = r.rows; total.value = r.total }).finally(() => loading.value = false) }
function handleQuery() { queryParams.value.pageNum = 1; getList() }
function resetQuery() { proxy.resetForm("queryRef"); handleQuery() }
function handleSelectionChange(sel) { ids.value = sel.map(i => i.templateId); single.value = sel.length != 1; multiple.value = !sel.length }
function reset() { form.value = { templateId: undefined, templateCode: "", templateName: "", titleTpl: "", contentTpl: "", linkTpl: "", weChatTemplateId: "", weChatFieldsJson: "", status: "0", remark: "" }; proxy.resetForm("formRef") }
function handleAdd() { reset(); open.value = true; title.value = "新增通知範本" }
function handleUpdate(row) { reset(); getTemplate(row?.templateId || ids.value[0]).then(r => { form.value = r.data; open.value = true; title.value = "修改通知範本" }) }
function submitForm() {
  proxy.$refs["formRef"].validate(valid => {
    if (!valid) return
    const req = form.value.templateId != undefined ? updateTemplate : addTemplate
    req(form.value).then(() => { proxy.$modal.msgSuccess("儲存成功"); open.value = false; getList() })
  })
}
function handleDelete(row) {
  const target = row?.templateId || ids.value
  proxy.$modal.confirm("是否確認刪除選取的通知範本？").then(() => delTemplate(target)).then(() => { getList(); proxy.$modal.msgSuccess("刪除成功") }).catch(() => {})
}
getList()
</script>

<style scoped>
.hint { color: #909399; font-size: 12px; margin-left: 120px; }
</style>
