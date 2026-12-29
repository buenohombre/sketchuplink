module SketchupLink
  # Safely leaves and restores SketchUp's active group editing context (model.active_path)
  # around operations that clear, rebuild, reparent, transform, hide, or erase groups.
  #
  # Calling entities.clear! or group.erase! on a group that is currently in model.active_path
  # (for example, when a Drilling or individual hole markup group inside a Panel is selected
  # for editing) destroys the active editing context and causes SketchUp to freeze/crash.
  module EditContext
    class << self
      # Sets model.active_path only when supported and every entry in path is valid.
      def safe_set_active_path(model, path)
        return unless model && model.respond_to?(:active_path=)
        return if path && path.any? { |entity| entity.nil? || !entity.valid? }

        target = path.nil? || path.empty? ? nil : path
        model.active_path = target unless model.active_path == target
      end

      # If model.active_path currently enters any of target_groups, captures the active
      # panel/drilling/hole selection state, clears selection, and exits active_path above
      # the outermost matching target group. Must be called BEFORE model.start_operation.
      #
      # Returns a snapshot Hash when active_path was exited, or nil if no change was needed.
      def exit_if_inside(model, target_groups)
        return nil unless model && model.respond_to?(:active_path)

        path = model.active_path
        return nil if path.nil? || path.empty?

        targets = Array(target_groups).compact
        return nil if targets.empty?

        cut_index = path.index { |entity| targets.include?(entity) }
        return nil unless cut_index

        snapshot = capture_snapshot(model, path, cut_index)
        model.selection.clear

        new_path = cut_index > 0 ? path[0...cut_index] : nil
        begin
          model.active_path = new_path if model.respond_to?(:active_path=)
        rescue StandardError
          nil
        end

        # Fallback: guarantee none of targets remain in model.active_path.
        while model.active_path&.any? { |entity| targets.include?(entity) }
          break unless model.close_active
        end

        snapshot
      end

      # Runs the block with model.active_path safely closed above panel's group, then
      # restores the drilling/hole (or panel) selection once the block finishes.
      # Call OUTSIDE model.start_operation so active_path transitions happen cleanly.
      def with_panel_closed(model, panel)
        group = panel&.entity(model)
        snapshot = group ? exit_if_inside(model, group) : nil
        begin
          yield
        ensure
          restore_panel_context(model, panel, snapshot) if snapshot
        end
      end

      # Runs the block with model.active_path safely closed above container's group, then
      # restores any nested panel/drilling/hole selection once the block finishes.
      def with_container_closed(model, container)
        group = container&.entity(model)
        snapshot = group ? exit_if_inside(model, group) : nil
        begin
          yield
        ensure
          if snapshot && snapshot[:panel_id]
            panel = SketchupLink.object_registry.find(snapshot[:panel_id])
            restore_panel_context(model, panel, snapshot) if panel.is_a?(Panel)
          end
        end
      end

      # Restores the drilling/hole edit context on a panel after its geometry was rebuilt
      # (or after an aborted operation). Safe to call even if the drilling/hole was deleted.
      def restore_panel_context(model, panel, snapshot)
        return unless model && panel && snapshot

        panel_group = panel.entity(model)
        return unless panel_group

        ancestor_groups = panel.ancestors.map { |container| container.entity(model) }
        return if ancestor_groups.any?(&:nil?)

        drilling_id = snapshot[:drilling_id]
        hole_index = snapshot[:hole_index]

        if drilling_id
          rebuilt_drilling = panel.drilling_group(drilling_id, model)
          if rebuilt_drilling
            rebuilt_hole = !hole_index.nil? ? panel.hole_group(drilling_id, hole_index, model) : nil
            if rebuilt_hole
              safe_set_active_path(model, ancestor_groups + [panel_group, rebuilt_drilling])
              model.selection.clear
              model.selection.add(rebuilt_hole)
              return
            end

            safe_set_active_path(model, ancestor_groups + [panel_group])
            model.selection.clear
            model.selection.add(rebuilt_drilling)
            return
          end
        end

        safe_set_active_path(model, ancestor_groups)
        model.selection.clear
        model.selection.add(panel_group)
      rescue StandardError => error
        puts "SketchUp Link: could not restore edit context: #{error.class}: #{error.message}"
      end

      private

      def capture_snapshot(model, path, cut_index)
        panel_id = nil
        drilling_id = nil
        hole_index = nil

        model.selection.each do |entity|
          next unless entity.is_a?(Sketchup::Group) && entity.valid?

          did = entity.get_attribute(DICT_NAME, 'drilling_id')
          if did
            drilling_id = did
            hole_index = entity.get_attribute(DICT_NAME, 'hole_index')
            break
          end
        end

        path[cut_index..].reverse_each do |entity|
          next unless entity.is_a?(Sketchup::Group) && entity.valid?

          if drilling_id.nil?
            did = entity.get_attribute(DICT_NAME, 'drilling_id')
            if did
              drilling_id = did
              hole_index = entity.get_attribute(DICT_NAME, 'hole_index')
            end
          end

          if panel_id.nil? && entity.get_attribute(DICT_NAME, 'type') == 'Panel'
            panel_id = entity.get_attribute(DICT_NAME, 'id')
          end
        end

        {
          panel_id: panel_id,
          drilling_id: drilling_id,
          hole_index: hole_index
        }
      end
    end
  end
end
