<template>
  <div class="app-container">
    <el-form :model="queryParams" ref="queryRef" :inline="true">
      <el-form-item label="名稱" prop="linkName"><el-input v-model="queryParams.linkName" clearable style="width: 200px" @keyup.enter="handleQuery" /></el-form-item>
      <el-form-item><el-button type="primary" icon="Search" @click="handleQuery">搜尋</el-button><el-button icon="Refresh" @click="resetQuery">重置</el-button></el-form-item>
    </el-form>
    <el-row :gutter="10" class="mb8">
      <el-col :span="1.5"><el-button type="primary" plain icon="Plus" @click="handleAdd" v-hasPermi="['blog:link:add']">新增</el-button></el-col>
      <el-col :span="1.5"><el-button type="danger" plain icon="Delete" :disabled="multiple" @click="handleDelete()" v-hasPermi="['blog:link:remove']">刪除</el-button></el-col>
    </el-row>
    <el-table v-loading="loading" :data="list" @selection-change="handleSelectionChange">
      <el-table-column type="selection" width="55" align="center" />
      <el-table-column label="網站名稱" prop="linkName" width="180" />
      <el-table-column label="網址" prop="url" :show-overflow-tooltip="true" />
      <el-table-column label="說明" prop="description" :show-overflow-tooltip="true" />
      <el-table-column label="排序" prop="orderNum" align="center" width="80" />
      <el-table-column label="狀態" align="center" width="90"><template #default="s"><el-tag :type="s.row.status === '0' ? 'success' : 'info'">{{ s.row.status === '0' ? '顯示' : '隱藏' }}</el-tag></template></el-table-column>
      <el-table-column label="操作" align="center" width="140">
        <template #default="s">
          <el-button link type="primary" icon="Edit" @click="handleUpdate(s.row)" v-hasPermi="['blog:link:edit']">修改</el-button>
          <el-button link type="primary" icon="Delete" @click="handleDelete(s.row)" v-hasPermi="['blog:link:remove']">刪除</el-button>
        </template>
      </el-table-column>
    </el-table>
    <pagination v-show="total > 0" :total="total" v-model:page="queryParams.pageNum" v-model:limit="queryParams.pageSize" @pagination="getList" />

    <el-dialog :title="title" v-model="open" width="520px" append-to-body>
      <el-form ref="formRef" :model="form" :rules="rules" label-width="90px">
        <el-form-item label="網站名稱" prop="linkName"><el-input v-model="form.linkName" maxlength="50" /></el-form-item>
        <el-form-item label="網址" prop="url"><el-input v-model="form.url" maxlength="500" placeholder="https://" /></el-form-item>
        <el-form-item label="Logo 網址"><el-input v-model="form.logo" maxlength="500" placeholder="http(s):// 或站內路徑（選填）" /></el-form-item>
        <el-form-item label="說明"><el-input v-model="form.description" maxlength="200" /></el-form-item>
        <el-form-item label="排序"><el-input-number v-model="form.orderNum" :min="0" /></el-form-item>
        <el-form-item label="狀態"><el-radio-group v-model="form.status"><el-radio value="0">顯示</el-radio><el-radio value="1">隱藏</el-radio></el-radio-group></el-form-item>
      </el-form>
      <template #footer><el-button type="primary" @click="submitForm">確 定</el-button><el-button @click="open = false">取 消</el-button></template>
    </el-dialog>
  </div>
</template>

<script setup name="BlogLink">
import { listLink, getLink, addLink, updateLink, delLink } from "@/api/custom/blog"
const { proxy } = getCurrentInstance()
const list = ref([]); const open = ref(false); const loading = ref(true); const ids = ref([]); const multiple = ref(true); const total = ref(0); const title = ref("")
const data = reactive({
  form: {}, queryParams: { pageNum: 1, pageSize: 10, linkName: undefined },
  rules: {
    linkName: [{ required: true, message: "網站名稱不能為空", trigger: "blur" }],
    url: [{ required: true, message: "網址不能為空", trigger: "blur" }, { pattern: /^https?:\/\/.+/i, message: "必須是 http:// 或 https:// 開頭的完整網址", trigger: "blur" }]
  }
})
const { queryParams, form, rules } = toRefs(data)
function getList() { loading.value = true; listLink(queryParams.value).then(r => { list.value = r.rows; total.value = r.total }).finally(() => loading.value = false) }
function handleQuery() { queryParams.value.pageNum = 1; getList() }
function resetQuery() { proxy.resetForm("queryRef"); handleQuery() }
function handleSelectionChange(sel) { ids.value = sel.map(i => i.linkId); multiple.value = !sel.length }
function reset() { form.value = { linkId: undefined, linkName: "", url: "", logo: "", description: "", orderNum: 0, status: "0" }; proxy.resetForm("formRef") }
function handleAdd() { reset(); open.value = true; title.value = "新增友情連結" }
function handleUpdate(row) { reset(); getLink(row.linkId).then(r => { form.value = r.data; open.value = true; title.value = "修改友情連結" }) }
function submitForm() {
  proxy.$refs["formRef"].validate(valid => {
    if (!valid) return
    const req = form.value.linkId != undefined ? updateLink : addLink
    req(form.value).then(() => { proxy.$modal.msgSuccess("儲存成功"); open.value = false; getList() })
  })
}
function handleDelete(row) {
  const target = row?.linkId || ids.value
  proxy.$modal.confirm("是否確認刪除選取的連結？").then(() => delLink(target)).then(() => { getList(); proxy.$modal.msgSuccess("刪除成功") }).catch(() => {})
}
getList()
</script>
