<template>
  <div class="app-container">
    <el-row :gutter="10" class="mb8">
      <el-col :span="1.5"><el-button type="primary" plain icon="Plus" @click="handleAdd" v-hasPermi="['blog:category:add']">新增</el-button></el-col>
      <el-col :span="1.5"><el-button type="danger" plain icon="Delete" :disabled="multiple" @click="handleDelete()" v-hasPermi="['blog:category:remove']">刪除</el-button></el-col>
    </el-row>
    <el-table v-loading="loading" :data="list" @selection-change="handleSelectionChange">
      <el-table-column type="selection" width="55" align="center" />
      <el-table-column label="分類名稱" prop="categoryName" />
      <el-table-column label="圖片" width="90" align="center"><template #default="s"><el-image v-if="s.row.cover" :src="s.row.cover" fit="cover" style="width: 40px; height: 40px" :preview-src-list="[s.row.cover]" preview-teleported /></template></el-table-column>
      <el-table-column label="排序" prop="orderNum" align="center" width="90" />
      <el-table-column label="文章數" prop="articleCount" align="center" width="90" />
      <el-table-column label="操作" align="center" width="140">
        <template #default="s">
          <el-button link type="primary" icon="Edit" @click="handleUpdate(s.row)" v-hasPermi="['blog:category:edit']">修改</el-button>
          <el-button link type="primary" icon="Delete" @click="handleDelete(s.row)" v-hasPermi="['blog:category:remove']">刪除</el-button>
        </template>
      </el-table-column>
    </el-table>
    <pagination v-show="total > 0" :total="total" v-model:page="queryParams.pageNum" v-model:limit="queryParams.pageSize" @pagination="getList" />
    <el-dialog :title="title" v-model="open" width="420px" append-to-body>
      <el-form ref="formRef" :model="form" :rules="rules" label-width="80px">
        <el-form-item label="名稱" prop="categoryName"><el-input v-model="form.categoryName" maxlength="50" /></el-form-item>
        <el-form-item label="排序"><el-input-number v-model="form.orderNum" :min="0" /></el-form-item>
        <el-form-item label="圖片">
          <el-input v-model="form.cover" placeholder="貼上網址或上傳（選填）" style="width: 220px" />
          <el-upload :action="uploadAction" :headers="headers" :show-file-list="false" accept=".png,.jpg,.jpeg,.gif,.webp" :on-success="(res) => res.code === 200 ? form.cover = res.data.url : proxy.$modal.msgError(res.msg)" style="margin-left: 8px"><el-button>上傳</el-button></el-upload>
        </el-form-item>
      </el-form>
      <template #footer><el-button type="primary" @click="submitForm">確 定</el-button><el-button @click="open = false">取 消</el-button></template>
    </el-dialog>
  </div>
</template>

<script setup name="BlogCategory">
import { listCategory, addCategory, updateCategory, delCategory, blogUploadPath } from "@/api/custom/blog"
import { getToken } from "@/utils/auth"
const uploadAction = import.meta.env.VITE_APP_BASE_API + blogUploadPath
const headers = { Authorization: "Bearer " + getToken() }
const { proxy } = getCurrentInstance()
const list = ref([]); const open = ref(false); const loading = ref(true); const ids = ref([]); const multiple = ref(true); const total = ref(0); const title = ref("")
const data = reactive({ form: {}, queryParams: { pageNum: 1, pageSize: 10 }, rules: { categoryName: [{ required: true, message: "分類名稱不能為空", trigger: "blur" }] } })
const { queryParams, form, rules } = toRefs(data)
function getList() { loading.value = true; listCategory(queryParams.value).then(r => { list.value = r.rows; total.value = r.total }).finally(() => loading.value = false) }
function handleSelectionChange(sel) { ids.value = sel.map(i => i.categoryId); multiple.value = !sel.length }
function reset() { form.value = { categoryId: undefined, categoryName: "", orderNum: 0, cover: "" }; proxy.resetForm("formRef") }
function handleAdd() { reset(); open.value = true; title.value = "新增分類" }
function handleUpdate(row) { reset(); form.value = { ...row }; open.value = true; title.value = "修改分類" }
function submitForm() {
  proxy.$refs["formRef"].validate(valid => {
    if (!valid) return
    const req = form.value.categoryId != undefined ? updateCategory : addCategory
    req(form.value).then(() => { proxy.$modal.msgSuccess("儲存成功"); open.value = false; getList() })
  })
}
function handleDelete(row) {
  const target = row?.categoryId || ids.value
  proxy.$modal.confirm("是否確認刪除選取的分類？").then(() => delCategory(target)).then(() => { getList(); proxy.$modal.msgSuccess("刪除成功") }).catch(() => {})
}
getList()
</script>
