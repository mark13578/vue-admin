/**
 * 密碼強度規則
 * 根據引數 chrtype 動態生成校驗規則
 *
 * chrtype 說明：
 *   0 - 任意字元（預設）
 *   1 - 純數字（0-9）
 *   2 - 純字母（a-z / A-Z）
 *   3 - 字母 + 數字（必須同時包含）
 *   4 - 字母 + 數字 + 特殊字元（必須同時包含，特殊字元：~!@#$%^&*()-=_+）
 */

import cache from '@/plugins/cache'

// 密碼限制類型
const pwdChrType = ref(cache.session.get('pwrChrtype') || '0')

// 各型別對應的正則、錯誤提示
const PWD_RULES = {
  '0': { pattern: /^[^<>"'|\\]+$/, message: '密碼不能包含非法字元：< > " \' \\ |' },
  '1': { pattern: /^[0-9]+$/, message: '密碼只能為數字（0-9）' },
  '2': { pattern: /^[a-zA-Z]+$/, message: '密碼只能為英文字母（a-z、A-Z）' },
  '3': { pattern: /^(?=.*[a-zA-Z])(?=.*[0-9])[a-zA-Z0-9]+$/, message: '密碼必須同時包含字母和數字' },
  '4': { pattern: /^(?=.*[A-Za-z])(?=.*\d)(?=.*[~!@#$%^&*()\-=_+])[A-Za-z\d~!@#$%^&*()\-=_+]+$/, message: '密碼必須同時包含字母、數字和特殊字元（~!@#$%^&*()-=_+）' }
}

export function usePasswordRule() {
  // 預設密碼校驗
  const pwdValidator = computed(() => {
    const rule = PWD_RULES[pwdChrType.value] || PWD_RULES['0']
    return [
      { required: true, message: '密碼不能為空', trigger: 'blur' },
      { min: 6, max: 20, message: '密碼長度必須介於 6 和 20 之間', trigger: 'blur' },
      { pattern: rule.pattern, message: rule.message, trigger: 'blur' }
    ]
  })
  // 校驗prompt的inputValidator函式
  const pwdPromptValidator = (value) => {
    const rule = PWD_RULES['0']
    if (!value || value.length < 6 || value.length > 20) {
      return '密碼長度必須介於 6 和 20 之間'
    }
    if (!rule.pattern.test(value)) {
      return rule.message
    }
  }
  // 個人中心密碼校驗
  const infoPwdValidator = computed(() => {
    const rule = PWD_RULES[pwdChrType.value] || PWD_RULES['0']
    return [
      { required: true, message: '新密碼不能為空', trigger: 'blur' },
      { min: 6, max: 20, message: '新密碼長度必須介於 6 和 20 之間', trigger: 'blur' },
      { pattern: rule.pattern, message: rule.message, trigger: 'blur' }
    ]
  })
  // 註冊頁面密碼校驗
  const registerPwdValidator = computed(() => {
    const rule = PWD_RULES['0']
    return [
      { required: true, message: '請輸入您的密碼', trigger: 'blur' },
      { min: 6, max: 20, message: '使用者密碼長度必須介於 6 和 20 之間', trigger: 'blur' },
      { pattern: rule.pattern, message: rule.message, trigger: 'blur' }
    ]
  })

  return {
    pwdChrType,
    pwdValidator,
    infoPwdValidator,
    pwdPromptValidator,
    registerPwdValidator
  }
}
