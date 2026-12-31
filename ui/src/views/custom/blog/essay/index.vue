<template>
  <div class="app-container">
    <el-form :model="queryParams" ref="queryRef" :inline="true">
      <el-form-item label="關鍵字" prop="keyword"><el-input v-model="queryParams.keyword" clearable style="width: 200px" @keyup.enter="handleQuery" /></el-form-item>
      <el-form-item label="狀態" prop="status">
        <el-select v-model="queryParams.status" clearable placeholder="全部" style="width: 120px"><el-option label="草稿" value="0" /><el-option label="已發布" value="1" /></el-select>
      </el-form-item>
      <el-form-item><el-button type="primary" icon="Search" @click="handleQuery">搜尋</el-button><el-button icon="Refresh" @click="resetQuery">重置</el-button></el-form-item>
    </el-form>
    <el-row :gutter="10" class="mb8">
      <el-col :span="1.5"><el-button type="primary" plain icon="Plus" @click="handleAdd" v-hasPermi="['blog:essay:add']">新增</el-button></el-col>
      <el-col :span="1.5"><el-button type="danger" plain icon="Delete" :disabled="multiple" @click="handleDelete()" v-hasPermi="['blog:essay:remove']">刪除</el-button></el-col>
    </el-row>
    <el-table v-loading="loading" :data="list" @selection-change="handleSelectionChange">
      <el-table-column type="selection" width="55" align="center" />
      <el-table-column label="內容" :show-overflow-tooltip="true">
        <template #default="s"><el-tag v-if="s.row.pinned" type="danger" size="small" class="mr4">置頂</el-tag>{{ s.row.content }}</template>
      </el-table-column>
      <el-table-column label="狀態" align="center" width="90"><template #default="s"><el-tag :type="s.row.status === '1' ? 'success' : 'info'">{{ s.row.status === '1' ? '已發布' : '草稿' }}</el-tag></template></el-table-column>
      <el-table-column label="發布時間" width="170" align="center"><template #default="s">{{ s.row.publishTime ? parseTime(s.row.publishTime) : '-' }}</template></el-table-column>
      <el-table-column label="操作" align="center" width="140">
        <template #default="s">
          <el-button link type="primary" icon="Edit" @click="handleUpdate(s.row)" v-hasPermi="['blog:essay:edit']">修改</el-button>
          <el-button link type="primary" icon="Delete" @click="handleDelete(s.row)" v-hasPermi="['blog:essay:remove']">刪除</el-button>
        </template>
      </el-table-column>
    </el-table>
    <pagination v-show="total > 0" :total="total" v-model:page="queryParams.pageNum" v-model:limit="queryParams.pageSize" @pagination="getList" />

    <el-dialog :title="title" v-model="open" width="640px" append-to-body>
      <el-form ref="formRef" :model="form" :rules="rules" label-width="70px">
        <el-form-item label="內容" prop="content"><el-input v-model="form.content" type="textarea" :rows="8" maxlength="4000" show-word-limit placeholder="隨手記下一段話，支援 Markdown" /></el-form-item>
        <el-form-item label="狀態"><el-radio-group v-model="form.status"><el-radio value="0">草稿</el-radio><el-radio value="1">發布</el-radio></el-radio-group></el-form-item>
        <el-form-item label="置頂"><el-switch v-model="form.pinned" /></el-form-item>
      </el-form>
      <template #footer><el-button type="primary" @click="submitForm">確 定</el-button><el-button @click="open = false">取 消</el-button></template>
    </el-dialog>
  </div>
</template>

<script setup name="BlogEssay">
import { listEssay, getEssay, addEssay, updateEssay, delEssay } from "@/api/custom/blog"
const { proxy } = getCurrentInstance()
const list = ref([]); const open = ref(false); const loading = ref(true); const ids = ref([]); const multiple = ref(true); const total = ref(0); const title = ref("")
const data = reactive({ form: {}, queryParams: { pageNum: 1, pageSize: 10, keyword: undefined, status: undefined }, rules: { content: [{ required: true, message: "內容不能為空", trigger: "blur" }] } })
const { queryParams, form, rules } = toRefs(data)
function getList() { loading.value = true; listEssay(queryParams.value).then(r => { list.value = r.rows; total.value = r.total }).finally(() => loading.value = false) }
function handleQuery() { queryParams.value.pageNum = 1; getList() }
function resetQuery() { proxy.resetForm("queryRef"); handleQuery() }
function handleSelectionChange(sel) { ids.value = sel.map(i => i.essayId); multiple.value = !sel.length }
function reset() { form.value = { essayId: undefined, content: "", status: "1", pinned: false }; proxy.resetForm("formRef") }
function handleAdd() { reset(); open.value = true; title.value = "新增隨筆" }
function handleUpdate(row) { reset(); getEssay(row.essayId).then(r => { form.value = r.data; open.value = true; title.value = "修改隨筆" }) }
function submitForm() {
  proxy.$refs["formRef"].validate(valid => {
    if (!valid) return
    const req = form.value.essayId != undefined ? updateEssay : addEssay
    req(form.value).then(() => { proxy.$modal.msgSuccess("儲存成功"); open.value = false; getList() })
  })
}
function handleDelete(row) {
  const target = row?.essayId || ids.value
  proxy.$modal.confirm("是否確認刪除選取的隨筆？").then(() => delEssay(target)).then(() => { getList(); proxy.$modal.msgSuccess("刪除成功") }).catch(() => {})
}
getList()
</script>

<style scoped>
.mr4 { margin-right: 4px; }
</style>
