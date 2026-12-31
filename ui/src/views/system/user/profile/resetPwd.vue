<template>
  <div>
  <el-alert v-if="userStore.pwdChangeRequired" type="warning" show-icon :closable="false" style="margin-bottom: 16px"
    title="請先修改密碼" description="您的密碼是初始密碼或已過期，改完密碼之前無法使用其他功能。" />
  <el-form ref="pwdRef" :model="user" :rules="rules" label-width="80px">
    <el-form-item label="舊密碼" prop="oldPassword">
      <el-input v-model="user.oldPassword" placeholder="請輸入舊密碼" type="password" show-password />
    </el-form-item>
    <el-form-item label="新密碼" prop="newPassword" :rules="infoPwdValidator">
      <el-input v-model="user.newPassword" placeholder="請輸入新密碼" type="password" show-password />
    </el-form-item>
    <el-form-item label="確認密碼" prop="confirmPassword">
      <el-input v-model="user.confirmPassword" placeholder="請確認新密碼" type="password" show-password />
    </el-form-item>
    <el-form-item>
      <el-button type="primary" @click="submit">儲存</el-button>
      <el-button type="danger" @click="close">關閉</el-button>
    </el-form-item>
  </el-form>
  </div>
</template>

<script setup>
import { usePasswordRule } from "@/utils/passwordRule"
import { updateUserPwd } from "@/api/system/user"
import useUserStore from "@/store/modules/user"
import router from "@/router"

const { proxy } = getCurrentInstance()
const { infoPwdValidator } = usePasswordRule()
const userStore = useUserStore()

const user = reactive({
  oldPassword: undefined,
  newPassword: undefined,
  confirmPassword: undefined
})

const equalToPassword = (rule, value, callback) => {
  if (user.newPassword !== value) {
    callback(new Error("兩次輸入的密碼不一致"))
  } else {
    callback()
  }
}

const rules = ref({
  oldPassword: [{ required: true, message: "舊密碼不能為空", trigger: "blur" }],
  confirmPassword: [{ required: true, message: "確認密碼不能為空", trigger: "blur" }, { required: true, validator: equalToPassword, trigger: "blur" }]
})

/** 提交按鈕 */
function submit() {
  proxy.$refs.pwdRef.validate(valid => {
    if (valid) {
      updateUserPwd(user.oldPassword, user.newPassword).then(() => {
        proxy.$modal.msgSuccess("修改成功")
        if (userStore.pwdChangeRequired) {
          userStore.pwdChangeRequired = false
          router.push("/")
        }
      })
    }
  })
}

/** 關閉按鈕 */
function close() {
  proxy.$tab.closePage()
}
</script>
