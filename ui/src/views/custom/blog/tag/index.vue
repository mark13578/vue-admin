<template>
  <div class="app-container">
    <el-form :model="queryParams" :inline="true">
      <el-form-item label="標籤"><el-input v-model="queryParams.tagName" clearable style="width: 200px" @keyup.enter="handleQuery" /></el-form-item>
      <el-form-item><el-button type="primary" icon="Search" @click="handleQuery">搜尋</el-button></el-form-item>
    </el-form>
    <el-row :gutter="10" class="mb8">
      <el-col :span="1.5"><el-button type="primary" plain icon="Plus" @click="handleAdd" v-hasPermi="['blog:tag:add']">新增</el-button></el-col>
      <el-col :span="1.5"><el-button type="danger" plain icon="Delete" :disabled="multiple" @click="handleDelete()" v-hasPermi="['blog:tag:remove']">刪除</el-button></el-col>
    </el-row>
    <el-table v-loading="loading" :data="list" @selection-change="handleSelectionChange">
      <el-table-column type="selection" width="55" align="center" />
      <el-table-column label="標籤" prop="tagName" />
      <el-table-column label="文章數" prop="articleCount" align="center" width="90" />
      <el-table-column label="操作" align="center" width="100">
        <template #default="s"><el-button link type="primary" icon="Delete" @click="handleDelete(s.row)" v-hasPermi="['blog:tag:remove']">刪除</el-button></template>
      </el-table-column>
    </el-table>
    <pagination v-show="total > 0" :total="total" v-model:page="queryParams.pageNum" v-model:limit="queryParams.pageSize" @pagination="getList" />
    <div class="hint">在文章裡直接輸入新標籤也會自動建立。刪除標籤不會刪除文章，只是文章不再掛這個標籤。</div>
  </div>
</template>

<script setup name="BlogTag">
import { listTag, addTag, delTag } from "@/api/custom/blog"
const { proxy } = getCurrentInstance()
const list = ref([]); const loading = ref(true); const ids = ref([]); const multiple = ref(true); const total = ref(0)
const queryParams = ref({ pageNum: 1, pageSize: 10, tagName: undefined })
function getList() { loading.value = true; listTag(queryParams.value).then(r => { list.value = r.rows; total.value = r.total }).finally(() => loading.value = false) }
function handleQuery() { queryParams.value.pageNum = 1; getList() }
function handleSelectionChange(sel) { ids.value = sel.map(i => i.tagId); multiple.value = !sel.length }
function handleAdd() {
  proxy.$prompt("標籤名稱", "新增標籤", { inputPattern: /\S+/, inputErrorMessage: "標籤名稱不能為空" })
    .then(({ value }) => addTag({ tagName: value })).then(() => { proxy.$modal.msgSuccess("新增成功"); getList() }).catch(() => {})
}
function handleDelete(row) {
  const target = row?.tagId || ids.value
  proxy.$modal.confirm("是否確認刪除選取的標籤？").then(() => delTag(target)).then(() => { getList(); proxy.$modal.msgSuccess("刪除成功") }).catch(() => {})
}
getList()
</script>

<style scoped>
.hint { color: #909399; font-size: 12px; margin-top: 8px; }
</style>
