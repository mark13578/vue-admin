<template>
   <div class="app-container">
      <el-alert
         v-if="tenantEnabled === false"
         type="warning"
         show-icon
         :closable="false"
         style="margin-bottom: 16px"
         title="目前未啟用多租戶"
         description="後端設定 Tenant:Enabled 為 false，登入頁不會出現租戶代碼，這裡建立的租戶暫時無法登入。要啟用請在後端設定 Tenant:Enabled=true 後重新啟動。"
      />

      <el-form :model="queryParams" ref="queryRef" :inline="true" v-show="showSearch">
         <el-form-item label="租戶代碼" prop="tenantCode">
            <el-input v-model="queryParams.tenantCode" placeholder="請輸入租戶代碼" clearable style="width: 200px" @keyup.enter="handleQuery" />
         </el-form-item>
         <el-form-item label="租戶名稱" prop="tenantName">
            <el-input v-model="queryParams.tenantName" placeholder="請輸入租戶名稱" clearable style="width: 200px" @keyup.enter="handleQuery" />
         </el-form-item>
         <el-form-item label="狀態" prop="status">
            <el-select v-model="queryParams.status" placeholder="租戶狀態" clearable style="width: 200px">
               <el-option v-for="dict in sys_normal_disable" :key="dict.value" :label="dict.label" :value="dict.value" />
            </el-select>
         </el-form-item>
         <el-form-item>
            <el-button type="primary" icon="Search" @click="handleQuery">搜尋</el-button>
            <el-button icon="Refresh" @click="resetQuery">重置</el-button>
         </el-form-item>
      </el-form>

      <el-row :gutter="10" class="mb8">
         <el-col :span="1.5">
            <el-button type="primary" plain icon="Plus" @click="handleAdd" v-hasPermi="['system:tenant:add']">新增</el-button>
         </el-col>
         <right-toolbar v-model:showSearch="showSearch" @queryTable="getList"></right-toolbar>
      </el-row>

      <el-table v-loading="loading" :data="tenantList">
         <el-table-column label="租戶代碼" align="center" prop="tenantCode" min-width="110" show-overflow-tooltip />
         <el-table-column label="租戶名稱" align="center" prop="tenantName" min-width="140" show-overflow-tooltip />
         <el-table-column label="使用者數" align="center" prop="userCount" width="80">
            <template #default="scope">{{ scope.row.userCount ?? "-" }}</template>
         </el-table-column>
         <el-table-column label="資料庫" align="center" width="120">
            <template #default="scope">
               <el-tooltip v-if="scope.row.dedicated" placement="top" :content="scope.row.dbError ? ('升級失敗：' + scope.row.dbError) : scope.row.dbConnection">
                  <el-tag :type="scope.row.dbError ? 'danger' : 'warning'">{{ scope.row.dbError ? "專屬（異常）" : "專屬" }}</el-tag>
               </el-tooltip>
               <el-tag v-else type="info">共用</el-tag>
            </template>
         </el-table-column>
         <el-table-column label="狀態" align="center" width="70">
            <template #default="scope">
               <el-switch
                  v-model="scope.row.status"
                  active-value="0"
                  inactive-value="1"
                  :disabled="scope.row.isDefault || !checkPermi(['system:tenant:edit'])"
                  @change="handleStatusChange(scope.row)"
               />
            </template>
         </el-table-column>
         <el-table-column label="到期時間" align="center" width="170">
            <template #default="scope">
               <span v-if="!scope.row.expireTime" class="text-muted">永不過期</span>
               <span v-else :style="scope.row.expired ? 'color: var(--el-color-danger)' : ''">
                  {{ parseTime(scope.row.expireTime) }}{{ scope.row.expired ? "（已到期）" : "" }}
               </span>
            </template>
         </el-table-column>
         <el-table-column label="建立時間" align="center" width="165">
            <template #default="scope">
               <span>{{ parseTime(scope.row.createTime) }}</span>
            </template>
         </el-table-column>
         <el-table-column label="操作" width="300" align="center" fixed="right" class-name="small-padding fixed-width">
            <template #default="scope">
               <el-button
                  link
                  type="primary"
                  icon="Right"
                  :disabled="scope.row.isDefault || scope.row.status !== '0' || scope.row.expired || tenantEnabled === false"
                  @click="handleEnter(scope.row)"
                  v-hasPermi="['system:tenant:list']"
               >進入</el-button>
               <el-button link type="primary" icon="Edit" @click="handleUpdate(scope.row)" v-hasPermi="['system:tenant:edit']">修改</el-button>
               <el-button v-if="scope.row.dedicated" link type="primary" icon="Refresh" @click="handleUpgrade(scope.row)" v-hasPermi="['system:tenant:edit']">升級資料庫</el-button>
               <el-button link type="primary" icon="Key" @click="handleResetPwd(scope.row)" v-hasPermi="['system:tenant:resetPwd']">重設密碼</el-button>
               <el-button
                  link
                  type="primary"
                  icon="Delete"
                  :disabled="scope.row.isDefault || scope.row.status !== '1'"
                  @click="handleDelete(scope.row)"
                  v-hasPermi="['system:tenant:remove']"
               >刪除</el-button>
            </template>
         </el-table-column>
      </el-table>

      <pagination v-show="total > 0" :total="total" v-model:page="queryParams.pageNum" v-model:limit="queryParams.pageSize" @pagination="getList" />

      <!-- 新增或修改租戶 -->
      <el-dialog :title="title" v-model="open" width="520px" append-to-body>
         <el-form ref="tenantRef" :model="form" :rules="rules" label-width="100px">
            <el-form-item label="租戶代碼" prop="tenantCode">
               <el-input v-model="form.tenantCode" :disabled="!isAdd" placeholder="登入時輸入，英文小寫、數字、_ 或 -" maxlength="32" />
            </el-form-item>
            <el-form-item label="租戶名稱" prop="tenantName">
               <el-input v-model="form.tenantName" placeholder="請輸入租戶名稱" maxlength="100" />
            </el-form-item>
            <el-form-item label="到期時間" prop="expireTime">
               <el-date-picker
                  v-model="form.expireTime"
                  type="datetime"
                  value-format="YYYY-MM-DDTHH:mm:ss"
                  placeholder="不選代表永不過期"
                  :disabled-date="disabledPast"
                  :disabled="form.isDefault"
                  style="width: 100%"
               />
            </el-form-item>
            <template v-if="isAdd && dbStatus.dedicatedDatabase">
               <el-form-item label="資料庫">
                  <el-radio-group v-model="form.dedicatedDatabase">
                     <el-radio :value="false">共用主資料庫</el-radio>
                     <el-radio :value="true">專屬資料庫</el-radio>
                  </el-radio-group>
               </el-form-item>
               <el-form-item v-if="form.dedicatedDatabase" label="連線字串">
                  <el-input v-model="form.dbConnection" type="textarea" :rows="2" :placeholder="dbStatus.hasTemplate ? '留空：依設定的範本自動產生' : '必填，例如 Server=…;Database=…;Uid=…;Pwd=…'" />
                  <div class="el-form-item__error" style="position: static; color: var(--el-text-color-secondary)">資料庫不存在時會自動建立（帳號需有建立資料庫的權限）；連線字串含密碼，以明文存放在主資料庫。</div>
               </el-form-item>
            </template>
            <template v-if="isAdd">
               <el-form-item label="管理員帳號" prop="adminUserName">
                  <el-input v-model="form.adminUserName" placeholder="第一位管理員的帳號" maxlength="20" />
               </el-form-item>
               <el-form-item label="管理員密碼" prop="adminPassword">
                  <el-input v-model="form.adminPassword" type="password" show-password placeholder="5–20 個字元" maxlength="20" />
               </el-form-item>
            </template>
            <el-form-item label="備註" prop="remark">
               <el-input v-model="form.remark" type="textarea" placeholder="請輸入內容" />
            </el-form-item>
         </el-form>
         <template #footer>
            <div class="dialog-footer">
               <el-button type="primary" @click="submitForm">確 定</el-button>
               <el-button @click="cancel">取 消</el-button>
            </div>
         </template>
      </el-dialog>

      <!-- 重設密碼 -->
      <el-dialog title="重設租戶使用者密碼" v-model="pwdOpen" width="460px" append-to-body>
         <el-form ref="pwdRef" :model="pwdForm" :rules="pwdRules" label-width="90px">
            <el-form-item label="租戶">
               <span>{{ pwdForm.tenantName }}（{{ pwdForm.tenantCode }}）</span>
            </el-form-item>
            <el-form-item label="使用者帳號" prop="userName">
               <el-input v-model="pwdForm.userName" placeholder="要重設密碼的帳號" />
            </el-form-item>
            <el-form-item label="新密碼" prop="password">
               <el-input v-model="pwdForm.password" type="password" show-password placeholder="5–20 個字元" maxlength="20" />
            </el-form-item>
         </el-form>
         <template #footer>
            <div class="dialog-footer">
               <el-button type="primary" @click="submitPwd">確 定</el-button>
               <el-button @click="pwdOpen = false">取 消</el-button>
            </div>
         </template>
      </el-dialog>
   </div>
</template>

<script setup name="Tenant">
import { listTenant, getTenant, addTenant, updateTenant, changeTenantStatus, resetTenantPwd, enterTenant, delTenant, getTenantStatus, upgradeTenantDb } from "@/api/system/tenant"
import { checkPermi } from "@/utils/permission"

const { proxy } = getCurrentInstance()
const { sys_normal_disable } = useDict("sys_normal_disable")

const tenantList = ref([])
const open = ref(false)
const pwdOpen = ref(false)
const loading = ref(true)
const showSearch = ref(true)
const total = ref(0)
const title = ref("")
const isAdd = ref(true)
const tenantEnabled = ref(undefined)
const dbStatus = ref({ dedicatedDatabase: false, hasTemplate: false })

const data = reactive({
  form: {},
  pwdForm: {},
  queryParams: { pageNum: 1, pageSize: 10, tenantCode: undefined, tenantName: undefined, status: undefined },
  rules: {
    tenantCode: [
      { required: true, message: "租戶代碼不能為空", trigger: "blur" },
      { pattern: /^[a-z0-9][a-z0-9_-]{1,31}$/, message: "須為 2–32 個英文小寫、數字、_ 或 -，且以英數字開頭", trigger: "blur" }
    ],
    tenantName: [{ required: true, message: "租戶名稱不能為空", trigger: "blur" }],
    adminUserName: [
      { required: true, message: "管理員帳號不能為空", trigger: "blur" },
      { min: 2, max: 20, message: "帳號長度必須介於 2 和 20 之間", trigger: "blur" }
    ],
    adminPassword: [
      { required: true, message: "管理員密碼不能為空", trigger: "blur" },
      { min: 5, max: 20, message: "密碼長度必須介於 5 和 20 之間", trigger: "blur" }
    ]
  },
  pwdRules: {
    userName: [{ required: true, message: "使用者帳號不能為空", trigger: "blur" }],
    password: [
      { required: true, message: "新密碼不能為空", trigger: "blur" },
      { min: 5, max: 20, message: "密碼長度必須介於 5 和 20 之間", trigger: "blur" }
    ]
  }
})
const { queryParams, form, rules, pwdForm, pwdRules } = toRefs(data)

function disabledPast(date) {
  const today = new Date()
  today.setHours(0, 0, 0, 0)
  return date.getTime() < today.getTime()
}

function getList() {
  loading.value = true
  listTenant(queryParams.value).then(response => {
    tenantList.value = response.rows
    total.value = response.total
    loading.value = false
  })
}

function cancel() {
  open.value = false
  reset()
}

function reset() {
  form.value = {
    tenantId: undefined,
    tenantCode: undefined,
    tenantName: undefined,
    expireTime: null,
    adminUserName: "admin",
    adminPassword: undefined,
    dedicatedDatabase: false,
    dbConnection: undefined,
    remark: undefined
  }
  proxy.resetForm("tenantRef")
}

function handleQuery() {
  queryParams.value.pageNum = 1
  getList()
}

function resetQuery() {
  proxy.resetForm("queryRef")
  handleQuery()
}

function handleAdd() {
  reset()
  isAdd.value = true
  open.value = true
  title.value = "新增租戶"
}

function handleUpdate(row) {
  reset()
  getTenant(row.tenantId).then(response => {
    form.value = { ...response.data, isDefault: row.isDefault }
    isAdd.value = false
    open.value = true
    title.value = "修改租戶"
  })
}

function submitForm() {
  proxy.$refs["tenantRef"].validate(valid => {
    if (!valid) return
    if (isAdd.value) {
      addTenant(form.value).then(() => {
        proxy.$modal.msgSuccess("新增成功")
        open.value = false
        getList()
      })
    } else {
      updateTenant({
        tenantId: form.value.tenantId,
        tenantName: form.value.tenantName,
        expireTime: form.value.expireTime,
        remark: form.value.remark
      }).then(() => {
        proxy.$modal.msgSuccess("修改成功")
        open.value = false
        getList()
      })
    }
  })
}

/** 啟用／停用：失敗時把開關還原 */
function handleStatusChange(row) {
  const text = row.status === "0" ? "啟用" : "停用"
  const hint = row.status === "1" ? "，該租戶已登入的使用者會立即失效" : ""
  proxy.$modal.confirm("確認要" + text + "租戶「" + row.tenantName + "」嗎？" + hint).then(() => {
    return changeTenantStatus(row.tenantId, row.status)
  }).then(() => {
    proxy.$modal.msgSuccess(text + "成功")
    getList()
  }).catch(() => {
    row.status = row.status === "0" ? "1" : "0"
  })
}

function handleResetPwd(row) {
  pwdForm.value = { tenantId: row.tenantId, tenantName: row.tenantName, tenantCode: row.tenantCode, userName: "admin", password: undefined }
  pwdOpen.value = true
  proxy.resetForm("pwdRef")
}

function submitPwd() {
  proxy.$refs["pwdRef"].validate(valid => {
    if (!valid) return
    resetTenantPwd(pwdForm.value.tenantId, pwdForm.value.userName, pwdForm.value.password).then(() => {
      proxy.$modal.msgSuccess("密碼已重設")
      pwdOpen.value = false
    })
  })
}

/** 進入租戶：之後看到、改到的是該租戶的資料；整頁重新載入讓選單與各頁資料換成該租戶的 */
function handleEnter(row) {
  proxy.$modal.confirm("進入租戶「" + row.tenantName + "」後，你看到並修改的都是該租戶的資料，操作紀錄會留在該租戶裡，租戶管理員看得到。確定進入嗎？").then(() => {
    return enterTenant(row.tenantId)
  }).then(() => {
    window.location.href = "/index"
  }).catch(() => {})
}

function handleDelete(row) {
  proxy.$modal.confirm(
    "確認要永久刪除租戶「" + row.tenantName + "」（" + row.tenantCode + "）嗎？\n該租戶的所有使用者、角色、部門、公告與日誌都會一併刪除，無法復原。"
  ).then(() => delTenant(row.tenantId)).then(() => {
    getList()
    proxy.$modal.msgSuccess("刪除成功")
  }).catch(() => {})
}

getTenantStatus().then(res => {
  tenantEnabled.value = res.data && res.data.enabled
  if (res.data) dbStatus.value = { dedicatedDatabase: !!res.data.dedicatedDatabase, hasTemplate: !!res.data.hasTemplate }
})

function handleUpgrade(row) {
  proxy.$modal.confirm('替租戶「' + row.tenantName + '」的專屬資料庫補上新版的資料表與欄位？（可重複執行）').then(() => upgradeTenantDb(row.tenantId)).then(() => {
    proxy.$modal.msgSuccess("升級完成")
    getList()
  }).catch(() => {})
}
getList()
</script>
