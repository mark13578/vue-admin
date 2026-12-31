<template>
  <div class="app-container">
    <!-- 搜尋列 -->
    <el-form :model="queryParams" ref="queryRef" :inline="true">
      <el-form-item label="客戶名稱" prop="customerName">
        <el-input v-model="queryParams.customerName" placeholder="請輸入客戶名稱" clearable style="width: 200px" @keyup.enter="handleQuery" />
      </el-form-item>
      <el-form-item label="電話" prop="phone">
        <el-input v-model="queryParams.phone" placeholder="請輸入電話" clearable style="width: 200px" @keyup.enter="handleQuery" />
      </el-form-item>
      <el-form-item label="狀態" prop="status">
        <el-select v-model="queryParams.status" placeholder="全部" clearable style="width: 140px">
          <el-option label="正常" value="0" />
          <el-option label="停用" value="1" />
        </el-select>
      </el-form-item>
      <el-form-item>
        <el-button type="primary" icon="Search" @click="handleQuery">搜尋</el-button>
        <el-button icon="Refresh" @click="resetQuery">重置</el-button>
      </el-form-item>
    </el-form>

    <!-- 按鈕列：v-hasPermi 依權限字串顯示，沒有權限的人看不到按鈕 -->
    <el-row :gutter="10" class="mb8">
      <el-col :span="1.5"><el-button type="primary" plain icon="Plus" @click="handleAdd" v-hasPermi="['crm:customer:add']">新增</el-button></el-col>
      <el-col :span="1.5"><el-button type="success" plain icon="Edit" :disabled="single" @click="handleUpdate()" v-hasPermi="['crm:customer:edit']">修改</el-button></el-col>
      <el-col :span="1.5"><el-button type="danger" plain icon="Delete" :disabled="multiple" @click="handleDelete()" v-hasPermi="['crm:customer:remove']">刪除</el-button></el-col>
    </el-row>

    <!-- 表格 -->
    <el-table v-loading="loading" :data="customerList" @selection-change="handleSelectionChange">
      <el-table-column type="selection" width="55" align="center" />
      <el-table-column label="客戶編號" prop="customerId" width="100" align="center" />
      <el-table-column label="客戶名稱" prop="customerName" :show-overflow-tooltip="true" />
      <el-table-column label="電話" prop="phone" align="center" />
      <el-table-column label="電子郵件" prop="email" :show-overflow-tooltip="true" />
      <el-table-column label="狀態" align="center" width="90">
        <template #default="scope">
          <el-tag :type="scope.row.status === '0' ? 'success' : 'danger'">{{ scope.row.status === '0' ? '正常' : '停用' }}</el-tag>
        </template>
      </el-table-column>
      <el-table-column label="建立時間" prop="createTime" width="180" align="center">
        <template #default="scope"><span>{{ parseTime(scope.row.createTime) }}</span></template>
      </el-table-column>
      <el-table-column label="操作" align="center" width="160" class-name="small-padding fixed-width">
        <template #default="scope">
          <el-button link type="primary" icon="Edit" @click="handleUpdate(scope.row)" v-hasPermi="['crm:customer:edit']">修改</el-button>
          <el-button link type="primary" icon="Delete" @click="handleDelete(scope.row)" v-hasPermi="['crm:customer:remove']">刪除</el-button>
        </template>
      </el-table-column>
    </el-table>
    <pagination v-show="total > 0" :total="total" v-model:page="queryParams.pageNum" v-model:limit="queryParams.pageSize" @pagination="getList" />

    <!-- 新增／修改對話框 -->
    <el-dialog :title="title" v-model="open" width="500px" append-to-body>
      <el-form ref="customerRef" :model="form" :rules="rules" label-width="90px">
        <el-form-item label="客戶名稱" prop="customerName"><el-input v-model="form.customerName" placeholder="請輸入客戶名稱" /></el-form-item>
        <el-form-item label="電話" prop="phone"><el-input v-model="form.phone" placeholder="請輸入電話" /></el-form-item>
        <el-form-item label="電子郵件" prop="email"><el-input v-model="form.email" placeholder="請輸入電子郵件" /></el-form-item>
        <el-form-item label="狀態" prop="status">
          <el-radio-group v-model="form.status"><el-radio value="0">正常</el-radio><el-radio value="1">停用</el-radio></el-radio-group>
        </el-form-item>
        <el-form-item label="備註" prop="remark"><el-input v-model="form.remark" type="textarea" placeholder="請輸入備註" /></el-form-item>
      </el-form>
      <template #footer>
        <el-button type="primary" @click="submitForm">確 定</el-button>
        <el-button @click="open = false">取 消</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<script setup name="CrmCustomer">
import { listCustomer, getCustomer, addCustomer, updateCustomer, delCustomer } from "@/api/custom/crm"

const { proxy } = getCurrentInstance()

const customerList = ref([])
const open = ref(false)
const loading = ref(true)
const ids = ref([])
const single = ref(true)
const multiple = ref(true)
const total = ref(0)
const title = ref("")

const data = reactive({
  form: {},
  queryParams: { pageNum: 1, pageSize: 10, customerName: undefined, phone: undefined, status: undefined },
  rules: {
    customerName: [{ required: true, message: "客戶名稱不能為空", trigger: "blur" }],
    email: [{ type: "email", message: "電子郵件格式不正確", trigger: ["blur", "change"] }]
  }
})
const { queryParams, form, rules } = toRefs(data)

function getList() {
  loading.value = true
  listCustomer(queryParams.value).then(res => {
    customerList.value = res.rows
    total.value = res.total
  }).finally(() => { loading.value = false })
}
function handleQuery() { queryParams.value.pageNum = 1; getList() }
function resetQuery() { proxy.resetForm("queryRef"); handleQuery() }
function handleSelectionChange(selection) {
  ids.value = selection.map(item => item.customerId)
  single.value = selection.length != 1
  multiple.value = !selection.length
}
function reset() {
  form.value = { customerId: undefined, customerName: undefined, phone: undefined, email: undefined, status: "0", remark: undefined }
  proxy.resetForm("customerRef")
}
function handleAdd() { reset(); open.value = true; title.value = "新增客戶" }
function handleUpdate(row) {
  reset()
  const id = row?.customerId || ids.value[0]
  getCustomer(id).then(res => { form.value = res.data; open.value = true; title.value = "修改客戶" })
}
function submitForm() {
  proxy.$refs["customerRef"].validate(valid => {
    if (!valid) return
    const request = form.value.customerId != undefined ? updateCustomer : addCustomer
    request(form.value).then(() => {
      proxy.$modal.msgSuccess(form.value.customerId != undefined ? "修改成功" : "新增成功")
      open.value = false
      getList()
    })
  })
}
function handleDelete(row) {
  const customerIds = row?.customerId || ids.value
  proxy.$modal.confirm('是否確認刪除客戶編號為"' + customerIds + '"的資料？').then(() => delCustomer(customerIds)).then(() => {
    getList()
    proxy.$modal.msgSuccess("刪除成功")
  }).catch(() => {})
}

getList()
</script>
