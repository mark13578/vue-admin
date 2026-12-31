/**
 * 密碼規則
 * 長度與複雜度由後端依「登入原則」（每個租戶一份）檢查，錯誤訊息會直接顯示，
 * 前端只擋空白，避免和後端規則不同步。
 */
export function usePasswordRule() {
  const required = (message) => [{ required: true, message, trigger: 'blur' }]
  const pwdValidator = computed(() => required('密碼不能為空'))
  const infoPwdValidator = computed(() => required('新密碼不能為空'))
  const registerPwdValidator = computed(() => required('請輸入您的密碼'))
  const pwdPromptValidator = (value) => {
    if (!value) return '密碼不能為空'
  }
  return { pwdValidator, infoPwdValidator, pwdPromptValidator, registerPwdValidator }
}
