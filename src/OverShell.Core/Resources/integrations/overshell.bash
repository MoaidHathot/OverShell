# Source at the end of .bashrc. PS0 was added in bash 4.4. Never replace a DEBUG trap.
if [[ $- == *i* && -n ${OVERSHELL_TAB_ID-} && -z ${__overshell_marks-} ]] &&
    (( BASH_VERSINFO[0] > 4 || BASH_VERSINFO[0] == 4 && BASH_VERSINFO[1] >= 4 )); then
    __overshell_marks=first
    __overshell_begin() {
        local code=$?
        if [[ $__overshell_marks != first ]]; then printf '\033]133;D;%d\007' "$code"; fi
        __overshell_marks=ready
        return "$code"
    }
    __overshell_prompt() {
        local code=$?
        if [[ ${PS1-} != "${__overshell_wrapped-}" || -z ${__overshell_wrapped-} ]]; then
            __overshell_wrapped='\[\e]133;A\a\]'"${PS1-}"'\[\e]133;B\a\]'
            PS1=$__overshell_wrapped
        fi
        return "$code"
    }
    PS0=$'\033]133;C\007'"${PS0-}"
    if [[ $(declare -p PROMPT_COMMAND 2>/dev/null) == 'declare -a '* ]]; then
        PROMPT_COMMAND=(__overshell_begin "${PROMPT_COMMAND[@]}" __overshell_prompt)
    else
        PROMPT_COMMAND=$'__overshell_begin\n'"${PROMPT_COMMAND-}"$'\n__overshell_prompt'
    fi
fi
