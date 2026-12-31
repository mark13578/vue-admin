<template>
  <div class="app-container">
    <el-alert
      type="info"
      show-icon
      :closable="false"
      style="margin-bottom: 16px"
      title="登入原則以租戶為單位，只影響目前租戶的使用者"
      description="這裡的設定即時生效，不需要重新啟動。密碼規則套用在新增使用者、重設密碼、自行修改密碼與自助註冊；外部驗證（LDAP 等）的帳號不受密碼規則與密碼有效期限制。"
    />

    <el-form ref="formRef" :model="form" :rules="rules" label-width="150px" v-loading="loading" style="max-width: 760px">
      <el-divider content-position="left">登入安全</el-divider>
      <el-form-item label="登入驗證碼" prop="captchaEnabled">
        <el-switch v-model="form.captchaEnabled" />
        <span class="tip">登入頁與註冊頁是否需要輸入驗證碼</span>
      </el-form-item>
      <el-form-item label="開放自助註冊" prop="registerEnabled">
        <el-switch v-model="form.registerEnabled" />
        <span class="tip">開啟後登入頁會出現「立即註冊」，註冊者屬於本租戶</span>
      </el-form-item>
      <el-form-item label="登入失敗上限" prop="maxLoginFailures">
        <el-input-number v-model="form.maxLoginFailures" :min="0" :max="100" />
        <span class="tip">連續輸入錯誤達此次數就鎖定；0 表示不鎖定</span>
      </el-form-item>
      <el-form-item label="鎖定時間（分鐘）" prop="lockoutMinutes">
        <el-input-number v-model="form.lockoutMinutes" :min="1" :max="1440" :disabled="form.maxLoginFailures === 0" />
        <span class="tip">鎖定期間連正確的密碼也無法登入</span>
      </el-form-item>

      <el-divider content-position="left">密碼規則</el-divider>
      <el-form-item label="最小長度" prop="minLength">
        <el-input-number v-model="form.minLength" :min="1" :max="64" />
      </el-form-item>
      <el-form-item label="最大長度" prop="maxLength">
        <el-input-number v-model="form.maxLength" :min="1" :max="128" />
      </el-form-item>
      <el-form-item label="必須含英文字母">
        <el-switch v-model="form.requireLetter" />
      </el-form-item>
      <el-form-item label="必須含大小寫">
        <el-switch v-model="form.requireUpperAndLower" />
        <span class="tip">需同時有大寫與小寫字母（會一併要求含英文字母）</span>
      </el-form-item>
      <el-form-item label="必須含數字">
        <el-switch v-model="form.requireDigit" />
      </el-form-item>
      <el-form-item label="必須含特殊符號">
        <el-switch v-model="form.requireSpecial" />
        <span class="tip">例如 ! @ # $ % ^ &amp; *</span>
      </el-form-item>

      <el-divider content-position="left">初始密碼與更換</el-divider>
      <el-form-item label="初始密碼" prop="initialPassword">
        <el-input v-model="form.initialPassword" style="width: 260px" placeholder="新增使用者未填密碼時使用" />
        <span class="tip">必須符合上面的密碼規則</span>
      </el-form-item>
      <el-form-item label="首次登入須改密碼">
        <el-switch v-model="form.forceChangeInitialPassword" />
        <span class="tip">管理員新增或重設的密碼，使用者登入後必須先改掉才能使用系統</span>
      </el-form-item>
      <el-form-item label="密碼有效天數" prop="passwordValidDays">
        <el-input-number v-model="form.passwordValidDays" :min="0" :max="3650" />
        <span class="tip">超過天數就要求更換；0 表示永不過期</span>
      </el-form-item>

      <el-form-item>
        <el-button type="primary" icon="Check" :loading="saving" @click="submit" v-hasPermi="['system:loginPolicy:edit']">儲存</el-button>
        <el-button icon="RefreshLeft" @click="restoreDefaults" v-hasPermi="['system:loginPolicy:edit']">恢復預設值</el-button>
        <el-button icon="Refresh" @click="load">重新載入</el-button>
      </el-form-item>
    </el-form>
  </div>
</template>

<script setup name="LoginPolicy">
import { getLoginPolicy, saveLoginPolicy } from "@/api/system/loginPolicy"

const { proxy } = getCurrentInstance()

const loading = ref(false)
const saving = ref(false)
const defaults = ref({})
const form = ref({})

const rules = {
  minLength: [{ required: true, message: "請輸入最小長度", trigger: "blur" }],
  maxLength: [
    { required: true, message: "請輸入最大長度", trigger: "blur" },
    { validator: (r, v, cb) => (v < form.value.minLength ? cb(new Error("最大長度不能小於最小長度")) : cb()), trigger: "blur" }
  ],
  initialPassword: [{ required: true, message: "請輸入初始密碼", trigger: "blur" }]
}

function load() {
  loading.value = true
  getLoginPolicy().then(res => {
    form.value = { ...res.data }
    defaults.value = { ...res.defaults }
  }).finally(() => { loading.value = false })
}

function restoreDefaults() {
  form.value = { ...defaults.value }
  proxy.$modal.msgSuccess("已填入預設值，按「儲存」後才會生效")
}

function submit() {
  proxy.$refs.formRef.validate(valid => {
    if (!valid) return
    saving.value = true
    saveLoginPolicy(form.value).then(() => {
      proxy.$modal.msgSuccess("已儲存，立即生效")
      load()
    }).finally(() => { saving.value = false })
  })
}

load()
</script>

<style scoped>
.tip { margin-left: 12px; color: #909399; font-size: 13px; }
</style>
